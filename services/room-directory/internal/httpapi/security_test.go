package httpapi

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func configuration(t *testing.T, address, proxies, secret string) Config {
	t.Helper()
	c, err := LoadConfig(address, func(key string) string {
		if key == "ROOM_DIRECTORY_TRUSTED_PROXIES" {
			return proxies
		}
		if key == "ROOM_DIRECTORY_AUTH_TOKEN" {
			return secret
		}
		return ""
	})
	if err != nil {
		t.Fatal(err)
	}
	return c
}

func TestM54ENonLoopbackBindRequiresExplicitSecureProxy(t *testing.T) {
	for _, tc := range []struct {
		address, proxies, secret string
		allowed                  bool
	}{
		{"127.0.0.1:8080", "", "", true}, {"[::1]:8080", "", "", true}, {"localhost:8080", "", "", true},
		{":8080", "", "", false}, {"0.0.0.0:8080", "", "token", false}, {"192.168.1.2:8080", "", "token", false},
		{":8080", "10.0.0.2/32", "", false}, {":8080", "10.0.0.2/32", "token", true},
		{":8080", "0.0.0.0/0", "token", false}, {":8080", "::/0", "token", false}, {":8080", "bad", "token", false},
		{"example.com:8080", "10.0.0.2", "token", false}, {"127.0.0.1:bad", "", "", false},
	} {
		t.Run(tc.address+tc.proxies, func(t *testing.T) {
			_, err := LoadConfig(tc.address, func(key string) string {
				if key == "ROOM_DIRECTORY_TRUSTED_PROXIES" {
					return tc.proxies
				}
				if key == "ROOM_DIRECTORY_AUTH_TOKEN" {
					return tc.secret
				}
				return ""
			})
			if (err == nil) != tc.allowed {
				t.Fatalf("allowed=%v err=%v", tc.allowed, err)
			}
		})
	}
}

func TestM54ETrustedProxyHeadersAndInternalBoundary(t *testing.T) {
	c := configuration(t, ":8080", "10.0.0.2/32", "management-only")
	for _, tc := range []struct {
		peer, proto, forwarded, token, path string
		status                              int
	}{
		{"203.0.113.9:1", "https", "192.0.2.1", "", "/v1/auth/login", 403},
		{"10.0.0.2:1", "http", "192.0.2.1", "", "/v1/auth/login", 403},
		{"10.0.0.2:1", "https,http", "192.0.2.1", "", "/v1/auth/login", 403},
		{"10.0.0.2:1", "https", "192.0.2.1, 192.0.2.2", "", "/v1/auth/login", 400},
		{"10.0.0.2:1", "https", "192.0.2.1", "", "/v1/auth/login", 204},
		{"10.0.0.2:1", "https", "192.0.2.1", "", "/v1/internal/tickets/consume", 401},
		{"10.0.0.2:1", "https", "192.0.2.1", "user-access", "/v1/internal/tickets/consume", 401},
		{"10.0.0.2:1", "https", "192.0.2.1", "management-only", "/v1/internal/tickets/consume", 204},
		{"127.0.0.1:1", "", "", "", "/healthz", 204},
	} {
		t.Run(tc.peer+tc.proto+tc.token+tc.path, func(t *testing.T) {
			called := false
			h := c.Wrap(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
				called = true
				if tc.forwarded == "192.0.2.1" && r.RemoteAddr != "192.0.2.1:0" {
					t.Error("client IP not derived from trusted proxy")
				}
				if r.Header.Get("X-Forwarded-Proto") != "" {
					t.Error("forwarded headers survived boundary")
				}
				w.WriteHeader(204)
			}))
			r := httptest.NewRequest("POST", tc.path, strings.NewReader(`{}`))
			r.RemoteAddr = tc.peer
			r.Header.Set("X-Forwarded-Proto", tc.proto)
			r.Header.Set("X-Forwarded-For", tc.forwarded)
			r.Header.Set("Authorization", "Bearer "+tc.token)
			w := httptest.NewRecorder()
			h.ServeHTTP(w, r)
			if w.Code != tc.status || called != (tc.status == 204) {
				t.Fatalf("%d %s", w.Code, w.Body)
			}
			if w.Header().Get("X-Content-Type-Options") != "nosniff" || w.Header().Get("Cache-Control") != "no-store" {
				t.Fatal("missing security headers")
			}
		})
	}
}

func TestM54ELocalDevelopmentCannotForgeInternalAuthOrClientIP(t *testing.T) {
	c := configuration(t, "127.0.0.1:8080", "", "")
	h := c.Wrap(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.RemoteAddr != "127.0.0.1:1" {
			t.Fatal("untrusted XFF accepted")
		}
		w.WriteHeader(204)
	}))
	r := httptest.NewRequest("POST", "/v1/auth/login", nil)
	r.RemoteAddr = "127.0.0.1:1"
	r.Header.Set("X-Forwarded-For", "203.0.113.1")
	r.Header.Set("X-Forwarded-Proto", "https")
	w := httptest.NewRecorder()
	h.ServeHTTP(w, r)
	if w.Code != 204 {
		t.Fatal(w.Code)
	}
	r.URL.Path = "/v1/internal/tickets/consume"
	w = httptest.NewRecorder()
	h.ServeHTTP(w, r)
	if w.Code != 401 {
		t.Fatal("blank management secret accepted", w.Code)
	}
}
