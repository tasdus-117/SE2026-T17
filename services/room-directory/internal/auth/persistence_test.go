package auth

import (
	"context"
	"encoding/json"
	"net/http"
	"os"
	"path/filepath"
	"sync"
	"testing"
)

func TestPersistence_DB_T01_DuplicateRegistrationRejected(t *testing.T) {
	f := newFixture(t)
	body := `{"username":"synth_dup_user","password":"` + testPassword + `","displayName":"Dup User"}`
	if r := f.request(http.MethodPost, "/v1/auth/register", body, "", "10.0.0.1"); r.Code != http.StatusCreated {
		t.Fatalf("first register status=%d body=%s", r.Code, r.Body.String())
	}
	if r := f.request(http.MethodPost, "/v1/auth/register", `{"username":"SYNTH_DUP_USER","password":"`+testPassword+`"}`, "", "10.0.0.2"); r.Code != http.StatusConflict {
		t.Fatalf("duplicate register expected 409, got %d body=%s", r.Code, r.Body.String())
	}
	var count int
	if err := f.store.db.QueryRow(`SELECT COUNT(*) FROM users WHERE username = ? COLLATE NOCASE`, "synth_dup_user").Scan(&count); err != nil {
		t.Fatal(err)
	}
	if count != 1 {
		t.Fatalf("expected 1 user row, got %d", count)
	}
}

func TestPersistence_DB_T02_BackendRestartPreservesUsers(t *testing.T) {
	dbPath := filepath.Join(t.TempDir(), "private", "auth.db")
	c := testConfig()
	c.DBPath = dbPath

	// First backend instance: register synthetic account.
	s1, err := OpenStore(context.Background(), dbPath)
	if err != nil {
		t.Fatal(err)
	}
	svc1, err := NewService(s1, c)
	if err != nil {
		t.Fatal(err)
	}
	f1 := &fixture{s: svc1, store: s1, mux: http.NewServeMux()}
	svc1.Mount(f1.mux)
	if r := f1.request(http.MethodPost, "/v1/auth/register", `{"username":"synth_restart","password":"`+testPassword+`"}`, "", "10.0.0.1"); r.Code != http.StatusCreated {
		t.Fatalf("register status=%d", r.Code)
	}
	if err := s1.Close(); err != nil {
		t.Fatal(err)
	}

	// Second backend instance (restart): reopen same DB.
	s2, err := OpenStore(context.Background(), dbPath)
	if err != nil {
		t.Fatal(err)
	}
	defer s2.Close()
	svc2, err := NewService(s2, c)
	if err != nil {
		t.Fatal(err)
	}
	f2 := &fixture{s: svc2, store: s2, mux: http.NewServeMux()}
	svc2.Mount(f2.mux)
	if r := f2.request(http.MethodPost, "/v1/auth/login", `{"username":"synth_restart","password":"`+testPassword+`"}`, "", "10.0.0.1"); r.Code != http.StatusOK {
		t.Fatalf("login after restart expected 200, got %d body=%s", r.Code, r.Body.String())
	}
	if r := f2.request(http.MethodPost, "/v1/auth/register", `{"username":"synth_restart","password":"`+testPassword+`"}`, "", "10.0.0.2"); r.Code != http.StatusConflict {
		t.Fatalf("duplicate register after restart expected 409, got %d", r.Code)
	}
}

func TestPersistence_DB_T03_LogoutDoesNotDeleteAccount(t *testing.T) {
	f := newFixture(t)
	if r := f.request(http.MethodPost, "/v1/auth/register", `{"username":"synth_session","password":"`+testPassword+`"}`, "", "10.0.0.1"); r.Code != http.StatusCreated {
		t.Fatalf("register status=%d", r.Code)
	}
	login := f.request(http.MethodPost, "/v1/auth/login", `{"username":"synth_session","password":"`+testPassword+`"}`, "", "10.0.0.1")
	if login.Code != http.StatusOK {
		t.Fatalf("login status=%d", login.Code)
	}
	var payload struct {
		AccessToken string `json:"accessToken"`
	}
	if err := json.Unmarshal(login.Body.Bytes(), &payload); err != nil {
		t.Fatal(err)
	}
	if r := f.request(http.MethodPost, "/v1/auth/logout", `{}`, payload.AccessToken, "10.0.0.1"); r.Code != http.StatusNoContent {
		t.Fatalf("logout status=%d", r.Code)
	}
	if r := f.request(http.MethodPost, "/v1/auth/login", `{"username":"synth_session","password":"`+testPassword+`"}`, "", "10.0.0.2"); r.Code != http.StatusOK {
		t.Fatalf("re-login after logout expected 200, got %d", r.Code)
	}
}

func TestPersistence_DB_T04_WorkingDirectoryIndependence(t *testing.T) {
	dbPath := filepath.Join(t.TempDir(), "private", "auth.db")
	origWd, err := os.Getwd()
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = os.Chdir(origWd) }()

	dirA := t.TempDir()
	dirB := t.TempDir()
	if err := os.Chdir(dirA); err != nil {
		t.Fatal(err)
	}
	s1, err := OpenStore(context.Background(), dbPath)
	if err != nil {
		t.Fatal(err)
	}
	if s1.Path() != dbPath {
		t.Fatalf("unexpected store path %q != %q", s1.Path(), dbPath)
	}
	_ = s1.Close()

	if err := os.Chdir(dirB); err != nil {
		t.Fatal(err)
	}
	s2, err := OpenStore(context.Background(), dbPath)
	if err != nil {
		t.Fatal(err)
	}
	defer s2.Close()
	if s2.Path() != dbPath {
		t.Fatalf("absolute DB path changed across working directories: %q != %q", s2.Path(), dbPath)
	}
}

func TestPersistence_DB_T05_MigrationSafetyPreservesUsers(t *testing.T) {
	f := newFixture(t)
	if r := f.request(http.MethodPost, "/v1/auth/register", `{"username":"synth_migrate","password":"`+testPassword+`"}`, "", "10.0.0.1"); r.Code != http.StatusCreated {
		t.Fatalf("register status=%d", r.Code)
	}
	if err := f.store.migrate(context.Background()); err != nil {
		t.Fatalf("idempotent migrate failed: %v", err)
	}
	var count int
	if err := f.store.db.QueryRow(`SELECT COUNT(*) FROM users WHERE username = ? COLLATE NOCASE`, "synth_migrate").Scan(&count); err != nil {
		t.Fatal(err)
	}
	if count != 1 {
		t.Fatalf("expected existing user preserved after migrate, got %d", count)
	}
}

func TestPersistence_DB_T07_ConcurrentRegistrationCreatesSingleAccount(t *testing.T) {
	f := newFixture(t)
	const workers = 6
	var wg sync.WaitGroup
	codes := make([]int, workers)
	for i := 0; i < workers; i++ {
		wg.Add(1)
		go func(idx int) {
			defer wg.Done()
			ip := "10.0.1." + string(rune('1'+idx))
			r := f.request(http.MethodPost, "/v1/auth/register", `{"username":"synth_race","password":"`+testPassword+`"}`, "", ip)
			codes[idx] = r.Code
		}(i)
	}
	wg.Wait()
	created, conflict := 0, 0
	for _, code := range codes {
		if code == http.StatusCreated {
			created++
		} else if code == http.StatusConflict {
			conflict++
		}
	}
	if created != 1 || conflict != workers-1 {
		t.Fatalf("expected 1 created and %d conflicts, got created=%d conflict=%d codes=%v", workers-1, created, conflict, codes)
	}
}
