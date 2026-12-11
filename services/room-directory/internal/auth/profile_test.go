package auth

import (
	"context"
	"encoding/json"
	"net/http"
	"strings"
	"testing"
)

func TestRegisterOptionalDisplayName(t *testing.T) {
	for _, extra := range []string{"", `,"displayName":"   "`} {
		t.Run(extra, func(t *testing.T) {
			f := newFixture(t)
			w := f.request("POST", "/v1/auth/register", `{"username":"Player_One","password":"`+testPassword+`"`+extra+`}`, "", "127.0.0.1")
			if w.Code != 201 {
				t.Fatalf("register: %d %s", w.Code, w.Body)
			}
			var u User
			if err := json.Unmarshal(w.Body.Bytes(), &u); err != nil || u.DisplayName != "Player_One" {
				t.Fatalf("profile: %+v %v", u, err)
			}
		})
	}
	f := newFixture(t)
	if _, err := f.s.Register(context.Background(), "Player_One", strings.Repeat("x", 21), testPassword); err != ErrInvalidInput {
		t.Fatalf("legacy supplied name policy: %v", err)
	}
}

func TestDisplayNameUpdatePersistsAndRefreshUsesCurrentProfile(t *testing.T) {
	f := newFixture(t)
	u := f.user(t)
	tokens := f.login(t)
	name := strings.Repeat("N", 24)
	w := f.request("PATCH", "/v1/auth/display-name", `{"displayName":"  `+name+`  "}`, tokens.AccessToken, "127.0.0.1")
	if w.Code != 200 || w.Header().Get("Cache-Control") != "no-store" {
		t.Fatalf("update: %d %s", w.Code, w.Body)
	}
	var got map[string]string
	if err := json.Unmarshal(w.Body.Bytes(), &got); err != nil || got["userId"] != u.ID || got["username"] != u.Username || got["displayName"] != name {
		t.Fatalf("profile: %v %v", got, err)
	}
	var stored string
	if err := f.store.db.QueryRow(`SELECT display_name FROM users WHERE id = ?`, u.ID).Scan(&stored); err != nil || stored != name {
		t.Fatalf("SQLite: %q %v", stored, err)
	}
	refreshed, err := f.s.Refresh(context.Background(), tokens.RefreshToken)
	if err != nil || refreshed.User.DisplayName != name {
		t.Fatalf("refresh profile: %+v %v", refreshed.User, err)
	}
	claims, err := f.s.AuthenticateAccessToken(context.Background(), refreshed.AccessToken)
	if err != nil || claims.DisplayName != name {
		t.Fatalf("ticket identity source: %+v %v", claims, err)
	}
}

func TestDisplayNameRejectsInvalidUnauthorizedAndWriteSpam(t *testing.T) {
	f := newFixture(t)
	f.user(t)
	tokens := f.login(t)
	for _, token := range []string{"", "invalid"} {
		if w := f.request("PATCH", "/v1/auth/display-name", `{"displayName":"Valid Name"}`, token, "127.0.0.1"); w.Code != 401 {
			t.Fatalf("unauthorized: %d", w.Code)
		}
	}
	for _, name := range []string{"", " ", "x", strings.Repeat("x", 25), "bad\nname", "bad\u200bname"} {
		body, _ := json.Marshal(map[string]string{"displayName": name})
		w := f.request("PATCH", "/v1/auth/display-name", string(body), tokens.AccessToken, "127.0.0.1")
		if w.Code != 400 || !strings.Contains(w.Body.String(), "invalid_display_name") {
			t.Fatalf("invalid name: %d %s", w.Code, w.Body)
		}
	}
	for i := 0; i < 4; i++ {
		if w := f.request("PATCH", "/v1/auth/display-name", `{"displayName":"Valid Name"}`, tokens.AccessToken, "127.0.0.1"); w.Code != 200 {
			t.Fatalf("within rate: %d", w.Code)
		}
	}
	w := f.request("PATCH", "/v1/auth/display-name", `{"displayName":"Valid Name"}`, tokens.AccessToken, "127.0.0.2")
	if w.Code != http.StatusTooManyRequests || w.Header().Get("Retry-After") == "" {
		t.Fatalf("per-user quota: %d", w.Code)
	}
	f.clock.Add(61)
	if w := f.request("PATCH", "/v1/auth/display-name", `{"displayName":"Valid Name"}`, tokens.AccessToken, "127.0.0.1"); w.Code != 200 {
		t.Fatalf("rate reset: %d", w.Code)
	}
	if err := f.s.Logout(context.Background(), tokens.AccessToken); err != nil {
		t.Fatal(err)
	}
	if w := f.request("PATCH", "/v1/auth/display-name", `{"displayName":"Valid Name"}`, tokens.AccessToken, "127.0.0.1"); w.Code != 401 {
		t.Fatalf("revoked: %d", w.Code)
	}
}
