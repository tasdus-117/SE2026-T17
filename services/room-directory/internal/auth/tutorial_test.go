package auth

import (
	"context"
	"database/sql"
	"net/http"
	"os"
	"path/filepath"
	"testing"
)

func TestTutorialMigrationPreservesLegacyCredentialsAndSettings(t *testing.T) {
	ctx := context.Background()
	path := filepath.Join(t.TempDir(), "private", "auth.db")
	if err := os.Mkdir(filepath.Dir(path), 0700); err != nil {
		t.Fatal(err)
	}
	db, err := sql.Open("sqlite", path)
	if err != nil {
		t.Fatal(err)
	}
	passwords, err := newPasswordEngine(testConfig())
	if err != nil {
		t.Fatal(err)
	}
	hash, err := passwords.hash(ctx, testPassword)
	if err != nil {
		t.Fatal(err)
	}
	_, err = db.Exec(`CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, applied_at INTEGER NOT NULL);
		INSERT INTO schema_migrations VALUES (1, 1), (2, 2);` + initialSchema + settingsSchema)
	if err != nil {
		t.Fatal(err)
	}
	_, err = db.Exec(`INSERT INTO users (id,username,display_name,password_hash,created_at,updated_at) VALUES ('legacy-id','legacy_user','Legacy User',?,1,1);
		INSERT INTO user_settings VALUES ('legacy-id','{"fov":84}',7,1,1);`, hash)
	if err != nil {
		t.Fatal(err)
	}
	if err := db.Close(); err != nil {
		t.Fatal(err)
	}

	for i := 0; i < 2; i++ {
		store, err := OpenStore(ctx, path)
		if err != nil {
			t.Fatal(err)
		}
		service, err := NewService(store, testConfig())
		if err != nil {
			store.Close()
			t.Fatal(err)
		}
		tokens, loginErr := service.Login(ctx, "legacy_user", testPassword, "new-device")
		var settings string
		settingsErr := store.db.QueryRow(`SELECT settings_json FROM user_settings WHERE user_id='legacy-id'`).Scan(&settings)
		if err := store.Close(); err != nil {
			t.Fatal(err)
		}
		if loginErr != nil || tokens.User.ID != "legacy-id" || tokens.User.DisplayName != "Legacy User" ||
			tokens.TutorialStatus != "legacy" || tokens.SettingsRevision != 7 || settingsErr != nil || settings != `{"fov":84}` {
			t.Fatalf("migrated credentials, status or settings differ (login error %v, settings error %v)", loginErr, settingsErr)
		}
	}
}

func TestTutorialCompletionPersistsAcrossRefreshAndRestartAndIsAccountScoped(t *testing.T) {
	ctx := context.Background()
	f := newFixture(t)
	f.user(t)
	a := f.login(t)
	if a.TutorialStatus != "pending" {
		t.Fatalf("new account has status %q", a.TutorialStatus)
	}
	if _, err := f.s.Register(ctx, "SecondPlayer", "", testPassword); err != nil {
		t.Fatal(err)
	}
	b, err := f.s.Login(ctx, "SecondPlayer", testPassword, "same-device")
	if err != nil {
		t.Fatal(err)
	}
	complete := func(body, token string, want int) {
		t.Helper()
		r := f.request(http.MethodPut, "/me/tutorial-completion", body, token, "127.0.0.1")
		if r.Code != want {
			t.Fatalf("completion status=%d, want %d", r.Code, want)
		}
	}
	complete("", "", 401)
	complete(`{"userId":"`+b.User.ID+`"}`, a.AccessToken, 400)
	if f.login(t).TutorialStatus != "pending" {
		t.Fatal("sign-in and rejected completion must leave onboarding pending")
	}
	complete("", a.AccessToken, 204)
	complete("{}", a.AccessToken, 204)
	refreshed, err := f.s.Refresh(ctx, a.RefreshToken)
	if err != nil || refreshed.TutorialStatus != "completed" || refreshed.SettingsRevision != 0 {
		t.Fatalf("completion not present on refresh (error %v)", err)
	}
	second, err := f.s.Refresh(ctx, b.RefreshToken)
	if err != nil || second.TutorialStatus != "pending" {
		t.Fatalf("other account changed (error %v)", err)
	}
	if err := f.store.Close(); err != nil {
		t.Fatal(err)
	}
	reopened, err := OpenStore(ctx, f.store.Path())
	if err != nil {
		t.Fatal(err)
	}
	defer reopened.Close()
	service, err := NewService(reopened, testConfig())
	if err != nil {
		t.Fatal(err)
	}
	tokens, err := service.Login(ctx, a.User.Username, testPassword, "other-device")
	if err != nil || tokens.TutorialStatus != "completed" {
		t.Fatalf("completion not preserved across restart (error %v)", err)
	}
}
