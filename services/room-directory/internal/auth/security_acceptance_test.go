package auth

import (
	"fmt"
	"strings"
	"testing"
)

func TestM54EAuthRateLimitNoStoreAndSanitizedErrors(t *testing.T) {
	f := newFixture(t)
	for i := 0; i < 6; i++ {
		w := f.request("POST", "/v1/auth/login", fmt.Sprintf(`{"username":"unknown_%d","password":"wrong"}`, i), "", "192.0.2.1")
		want := 401
		if i == 5 {
			want = 429
		}
		if w.Code != want || w.Header().Get("Cache-Control") != "no-store" {
			t.Fatal(w.Code, w.Header())
		}
		if i == 5 && w.Header().Get("Retry-After") == "" {
			t.Fatal("no retry hint")
		}
	}
	f.user(t)
	tokens := f.login(t)
	_ = f.store.Close()
	w := f.request("GET", "/v1/auth/me", "", tokens.AccessToken, "127.0.0.1")
	if w.Code != 500 || !strings.Contains(w.Body.String(), "internal_error") || strings.Contains(w.Body.String(), "sql") || strings.Contains(w.Body.String(), "auth.db") {
		t.Fatalf("unsafe error: %d %s", w.Code, w.Body)
	}
}
