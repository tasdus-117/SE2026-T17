package auth

import (
	"context"
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

const testPassword = "my private lake has eleven boats"

func testConfig() Config { c := DefaultConfig(); c.Memory = 8192; c.Time = 1; c.Threads = 1; return c }

type fixture struct {
	s     *Service
	store *Store
	mux   *http.ServeMux
	clock atomic.Int64
}

func newFixture(t *testing.T) *fixture {
	t.Helper()
	c := testConfig()
	c.DBPath = filepath.Join(t.TempDir(), "private", "auth.db")
	store, err := OpenStore(context.Background(), c.DBPath)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() {
		if err := store.Close(); err != nil {
			t.Error(err)
		}
	})
	s, err := NewService(store, c)
	if err != nil {
		t.Fatal(err)
	}
	f := &fixture{s: s, store: store, mux: http.NewServeMux()}
	f.clock.Store(1800000000)
	s.now = func() time.Time { return time.Unix(f.clock.Load(), 0) }
	s.Mount(f.mux)
	return f
}
func (f *fixture) request(method, path, body, token, ip string) *httptest.ResponseRecorder {
	r := httptest.NewRequest(method, path, strings.NewReader(body))
	r.RemoteAddr = ip + ":43210"
	if token != "" {
		r.Header.Set("Authorization", "Bearer "+token)
	}
	w := httptest.NewRecorder()
	f.mux.ServeHTTP(w, r)
	return w
}
func (f *fixture) user(t *testing.T) User {
	t.Helper()
	u, err := f.s.Register(context.Background(), "Player_One", "Player One", testPassword)
	if err != nil {
		t.Fatal(err)
	}
	return u
}
func (f *fixture) login(t *testing.T) Tokens {
	t.Helper()
	tokens, err := f.s.Login(context.Background(), "player_one", testPassword, "device-1")
	if err != nil {
		t.Fatal(err)
	}
	return tokens
}

func TestStorePragmasMigrationsAndPersistence(t *testing.T) {
	path := filepath.Join(t.TempDir(), "private", "auth.db")
	ctx := context.Background()
	s, err := OpenStore(ctx, path)
	if err != nil {
		t.Fatal(err)
	}
	for pragma, want := range map[string]string{"journal_mode": "wal", "busy_timeout": "5000", "foreign_keys": "1"} {
		var got string
		if err := s.db.QueryRowContext(ctx, "PRAGMA "+pragma).Scan(&got); err != nil || got != want {
			t.Fatalf("%s=%s: %v", pragma, got, err)
		}
	}
	if runtime.GOOS != "windows" {
		for p, want := range map[string]os.FileMode{path: 0600, filepath.Dir(path): 0700} {
			info, err := os.Stat(p)
			if err != nil || info.Mode().Perm() != want {
				t.Fatalf("permissions %s: %v", p, err)
			}
		}
		public := filepath.Join(t.TempDir(), "public")
		if err := os.Mkdir(public, 0755); err != nil {
			t.Fatal(err)
		}
		if err := os.Chmod(public, 0755); err != nil {
			t.Fatal(err)
		}
		if unexpected, err := OpenStore(ctx, filepath.Join(public, "auth.db")); err == nil {
			unexpected.Close()
			t.Fatal("accepted a public database directory")
		}
	}
	c := testConfig()
	svc, err := NewService(s, c)
	if err != nil {
		t.Fatal(err)
	}
	_, err = svc.Register(ctx, "SavedUser", "Saved", testPassword)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.Close(); err != nil {
		t.Fatal(err)
	}
	s, err = OpenStore(ctx, path)
	if err != nil {
		t.Fatal(err)
	}
	defer s.Close()
	var count int
	if err = s.db.QueryRow(`SELECT COUNT(*) FROM schema_migrations`).Scan(&count); err != nil || count != 1 {
		t.Fatal(count, err)
	}
	svc, err = NewService(s, c)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = svc.Login(ctx, "saveduser", testPassword, ""); err != nil {
		t.Fatal(err)
	}
}

func TestRegisterValidationAndDuplicate(t *testing.T) {
	f := newFixture(t)
	for _, body := range []string{
		`{"username":"ab","displayName":"Good","password":"my private lake has eleven boats"}`,
		`{"username":"valid","displayName":"A\nB","password":"my private lake has eleven boats"}`,
		`{"username":"valid","displayName":"Good","password":"password123456789"}`,
	} {
		w := f.request("POST", "/v1/auth/register", body, "", "192.0.2.1")
		if w.Code != 400 {
			t.Fatal(w.Code, w.Body.String())
		}
	}
	w := f.request("POST", "/v1/auth/register", `{"username":"SomeUser","displayName":"  Good Name  ","password":"my private lake has eleven boats"}`, "", "192.0.2.2")
	if w.Code != 201 || !strings.Contains(w.Body.String(), `"displayName":"Good Name"`) {
		t.Fatal(w.Code, w.Body.String())
	}
	w = f.request("POST", "/v1/auth/register", `{"username":"someuser","displayName":"Other","password":"my private lake has eleven boats"}`, "", "192.0.2.3")
	if w.Code != 409 {
		t.Fatal(w.Code, w.Body.String())
	}
}

func TestLoginGenericErrorsAndDummyVerification(t *testing.T) {
	f := newFixture(t)
	f.user(t)
	var bodies []string
	for i, name := range []string{"PLAYER_ONE", "unknown_user"} {
		w := f.request("POST", "/v1/auth/login", fmt.Sprintf(`{"username":%q,"password":"wrong"}`, name), "", fmt.Sprintf("192.0.2.%d", i+1))
		if w.Code != 401 {
			t.Fatal(w.Code, w.Body.String())
		}
		bodies = append(bodies, w.Body.String())
	}
	if bodies[0] != bodies[1] || !strings.Contains(bodies[0], `"error":"invalid_credentials"`) {
		t.Fatal(bodies)
	}
	// Both unknown and known/wrong logins must acquire a hash worker; no unreliable wall-clock assertion.
	for i := 0; i < cap(f.s.passwords.workers); i++ {
		f.s.passwords.workers <- struct{}{}
	}
	for i := 0; i < cap(f.s.passwords.queue); i++ {
		f.s.passwords.queue <- struct{}{}
	}
	defer func() {
		for len(f.s.passwords.workers) > 0 {
			<-f.s.passwords.workers
		}
		for len(f.s.passwords.queue) > 0 {
			<-f.s.passwords.queue
		}
	}()
	for _, name := range []string{"player_one", "unknown_user"} {
		if _, err := f.s.Login(context.Background(), name, "wrong", ""); !errors.Is(err, ErrOverloaded) {
			t.Fatal("verification bypassed worker", err)
		}
	}
}

func TestHTTPRateLimitsAndProgressiveThrottle(t *testing.T) {
	f := newFixture(t)
	for i := 0; i < 6; i++ {
		w := f.request("POST", "/v1/auth/login", fmt.Sprintf(`{"username":"unknown_%d","password":"wrong"}`, i), "", "192.0.2.1")
		want := 401
		if i == 5 {
			want = 429
		}
		if w.Code != want {
			t.Fatal(i, w.Code, w.Body.String())
		}
	}
	f.clock.Add(60)
	body := `{"username":"same_user","password":"wrong"}`
	if w := f.request("POST", "/v1/auth/login", body, "", "192.0.2.1"); w.Code != 401 {
		t.Fatal(w.Code)
	}
	w := f.request("POST", "/v1/auth/login", body, "", "192.0.2.1")
	if w.Code != 429 || w.Header().Get("Retry-After") == "" {
		t.Fatal(w.Code)
	}
	f.clock.Add(1)
	if w := f.request("POST", "/v1/auth/login", body, "", "192.0.2.1"); w.Code != 401 {
		t.Fatal(w.Code)
	}
	w = f.request("POST", "/v1/auth/login", strings.Replace(body, "same_user", "SAME_USER", 1), "", "192.0.2.1")
	if w.Code != 429 || w.Header().Get("Retry-After") != "2" {
		t.Fatal(w.Code, w.Header())
	}
	for i := 0; i < 4; i++ {
		w = f.request("POST", "/v1/auth/register", `{}`, "", "192.0.2.8")
		want := 400
		if i == 3 {
			want = 429
		}
		if w.Code != want {
			t.Fatal(w.Code)
		}
	}
}

func TestHashQueueBoundAndCancellation(t *testing.T) {
	f := newFixture(t)
	p := f.s.passwords
	for i := 0; i < cap(p.workers); i++ {
		p.workers <- struct{}{}
	}
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan error, 1)
	go func() {
		release, err := p.acquire(ctx)
		if release != nil {
			release()
		}
		done <- err
	}()
	deadline := time.Now().Add(time.Second)
	for len(p.queue) != 1 && time.Now().Before(deadline) {
		time.Sleep(time.Millisecond)
	}
	if len(p.queue) != 1 {
		t.Fatal("waiter did not queue")
	}
	for len(p.queue) < cap(p.queue) {
		p.queue <- struct{}{}
	}
	w := f.request("POST", "/v1/auth/login", `{"username":"unknown","password":"wrong"}`, "", "192.0.2.1")
	if w.Code != 503 || w.Header().Get("Retry-After") == "" {
		t.Fatal(w.Code, w.Body.String())
	}
	cancel()
	if err := <-done; !errors.Is(err, context.Canceled) {
		t.Fatal(err)
	}
	for len(p.queue) > 0 {
		<-p.queue
	}
	for len(p.workers) > 0 {
		<-p.workers
	}
}

func TestRefreshRotationAndReuseRevokesFamily(t *testing.T) {
	f := newFixture(t)
	f.user(t)
	first := f.login(t)
	ctx := context.Background()
	next, err := f.s.Refresh(ctx, first.RefreshToken)
	if err != nil || next.RefreshToken == first.RefreshToken {
		t.Fatal(err)
	}
	if _, err = f.s.AuthenticateAccessToken(ctx, next.AccessToken); err != nil {
		t.Fatal(err)
	}
	if _, err = f.s.Refresh(ctx, first.RefreshToken); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
	for _, token := range []string{first.AccessToken, next.AccessToken} {
		if _, err = f.s.AuthenticateAccessToken(ctx, token); !errors.Is(err, ErrUnauthorized) {
			t.Fatal(err)
		}
	}
	if _, err = f.s.Refresh(ctx, next.RefreshToken); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
	var revoked sql.NullInt64
	if err = f.store.db.QueryRow(`SELECT revoked_at FROM auth_sessions`).Scan(&revoked); err != nil || !revoked.Valid {
		t.Fatal(revoked, err)
	}
}

func TestSessionExpiryBoundaries(t *testing.T) {
	t.Run("access_15m", func(t *testing.T) {
		f := newFixture(t)
		f.user(t)
		a := f.login(t)
		f.clock.Add(899)
		if _, err := f.s.AuthenticateAccessToken(context.Background(), a.AccessToken); err != nil {
			t.Fatal(err)
		}
		f.clock.Add(1)
		if _, err := f.s.AuthenticateAccessToken(context.Background(), a.AccessToken); !errors.Is(err, ErrUnauthorized) {
			t.Fatal(err)
		}
	})
	t.Run("refresh_idle_60m", func(t *testing.T) {
		f := newFixture(t)
		f.user(t)
		a := f.login(t)
		f.clock.Add(3600)
		if _, err := f.s.Refresh(context.Background(), a.RefreshToken); !errors.Is(err, ErrUnauthorized) {
			t.Fatal(err)
		}
	})
	t.Run("absolute_8h", func(t *testing.T) {
		f := newFixture(t)
		f.user(t)
		a := f.login(t)
		ctx := context.Background()
		for i := 0; i < 9; i++ {
			f.clock.Add(3000)
			var err error
			a, err = f.s.Refresh(ctx, a.RefreshToken)
			if err != nil {
				t.Fatal(i, err)
			}
		}
		f.clock.Add(1800)
		if _, err := f.s.Refresh(ctx, a.RefreshToken); !errors.Is(err, ErrUnauthorized) {
			t.Fatal(err)
		}
		if _, err := f.s.AuthenticateAccessToken(ctx, a.AccessToken); !errors.Is(err, ErrUnauthorized) {
			t.Fatal(err)
		}
	})
}

func TestLogoutHTTPRevokesBothTokens(t *testing.T) {
	f := newFixture(t)
	u := f.user(t)
	a := f.login(t)
	w := f.request("GET", "/v1/auth/me", "", a.AccessToken, "192.0.2.1")
	var got User
	if err := json.Unmarshal(w.Body.Bytes(), &got); err != nil || w.Code != 200 || got != u {
		t.Fatal(w.Code, err)
	}
	w = f.request("POST", "/v1/auth/logout", "", a.AccessToken, "192.0.2.1")
	if w.Code != 204 || w.Body.Len() != 0 {
		t.Fatal(w.Code, w.Body.String())
	}
	if w = f.request("GET", "/v1/auth/me", "", a.AccessToken, "192.0.2.1"); w.Code != 401 {
		t.Fatal(w.Code)
	}
	if _, err := f.s.Refresh(context.Background(), a.RefreshToken); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
}

func TestTokenStorageAndCleanup(t *testing.T) {
	f := newFixture(t)
	f.user(t)
	first := f.login(t)
	ctx := context.Background()
	current := first
	for i := 0; i < 3; i++ {
		f.clock.Add(3000)
		var err error
		current, err = f.s.Refresh(ctx, current.RefreshToken)
		if err != nil {
			t.Fatal(err)
		}
	}
	if err := f.store.cleanup(ctx, f.clock.Load()); err != nil {
		t.Fatal(err)
	}
	var count int
	if err := f.store.db.QueryRow(`SELECT COUNT(*) FROM refresh_tokens WHERE token_hash = ?`, tokenHash(first.RefreshToken)).Scan(&count); err != nil || count != 1 {
		t.Fatal("lost reuse proof", count, err)
	}
	var stored string
	if err := f.store.db.QueryRow(`SELECT token_hash FROM access_tokens LIMIT 1`).Scan(&stored); err != nil || stored == current.AccessToken || len(stored) != 64 {
		t.Fatal("raw token stored", err)
	}
	if _, err := f.s.Refresh(ctx, first.RefreshToken); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
	if err := f.store.cleanup(ctx, f.clock.Load()); err != nil {
		t.Fatal(err)
	}
	if err := f.store.db.QueryRow(`SELECT COUNT(*) FROM refresh_tokens`).Scan(&count); err != nil || count != 0 {
		t.Fatal("cascade cleanup", count, err)
	}
}

func TestConcurrentSQLiteAndRefreshReuse(t *testing.T) {
	f := newFixture(t)
	f.user(t)
	ctx := context.Background()
	first := f.login(t)
	var wg sync.WaitGroup
	errs := make(chan error, 12)
	for i := 0; i < 12; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			a, err := f.s.Login(ctx, "player_one", testPassword, "parallel")
			if err == nil {
				_, err = f.s.AuthenticateAccessToken(ctx, a.AccessToken)
			}
			errs <- err
		}()
	}
	wg.Wait()
	close(errs)
	for err := range errs {
		if err != nil {
			t.Fatal(err)
		}
	}
	var wins atomic.Int32
	for i := 0; i < 8; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			_, err := f.s.Refresh(ctx, first.RefreshToken)
			if err == nil {
				wins.Add(1)
			} else if !errors.Is(err, ErrUnauthorized) {
				t.Error(err)
			}
		}()
	}
	wg.Wait()
	if wins.Load() != 1 {
		t.Fatal("rotation must have one winner", wins.Load())
	}
	if _, err := f.s.AuthenticateAccessToken(ctx, first.AccessToken); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
}

func TestHTTPStrictJSONAndNoStore(t *testing.T) {
	f := newFixture(t)
	for _, body := range []string{`{"unexpected":true}`, `{} {}`, `{`, strings.Repeat("x", 8193)} {
		w := f.request("POST", "/v1/auth/register", body, "", "192.0.2.1")
		if w.Code != 400 || w.Header().Get("Cache-Control") != "no-store" {
			t.Fatal(w.Code, w.Body.String())
		}
	}
	w := f.request("GET", "/v1/auth/me", "", "bad", "192.0.2.1")
	if w.Code != 401 || w.Header().Get("Cache-Control") != "no-store" {
		t.Fatal(w.Code)
	}
	w = f.request("POST", "/v1/auth/logout", strings.Repeat("x", 8193), "bad", "192.0.2.1")
	if w.Code != 400 {
		t.Fatal("logout accepted oversized body", w.Code)
	}
}

func TestHTTPLoginRefreshAndTokenPrivacy(t *testing.T) {
	f := newFixture(t)
	f.user(t)
	w := f.request("POST", "/v1/auth/login", `{"username":"PLAYER_ONE","password":"my private lake has eleven boats","clientFingerprint":"device-2"}`, "", "192.0.2.1")
	var initial Tokens
	if err := json.Unmarshal(w.Body.Bytes(), &initial); err != nil || w.Code != 200 || !validToken(initial.AccessToken) || !validToken(initial.RefreshToken) || initial.ExpiresInSeconds != 900 {
		t.Fatal("invalid login response", w.Code, err)
	}
	if w.Header().Get("Cache-Control") != "no-store" {
		t.Fatal("cacheable credentials")
	}
	w = f.request("POST", "/v1/auth/refresh", fmt.Sprintf(`{"refreshToken":%q}`, initial.RefreshToken), "", "192.0.2.1")
	var rotated Tokens
	if err := json.Unmarshal(w.Body.Bytes(), &rotated); err != nil || w.Code != 200 || rotated.RefreshToken == initial.RefreshToken {
		t.Fatal(w.Code, err)
	}
	w = f.request("POST", "/v1/auth/refresh", fmt.Sprintf(`{"refreshToken":%q}`, initial.RefreshToken), "", "192.0.2.1")
	if w.Code != 401 {
		t.Fatal(w.Code)
	}
	w = f.request("GET", "/v1/auth/me", "", rotated.AccessToken, "192.0.2.1")
	if w.Code != 401 {
		t.Fatal("replay failed to revoke rotated token")
	}
	var rawCount int
	if err := f.store.db.QueryRow(`SELECT COUNT(*) FROM refresh_tokens WHERE token_hash IN (?,?)`, initial.RefreshToken, rotated.RefreshToken).Scan(&rawCount); err != nil || rawCount != 0 {
		t.Fatal("plaintext token persistence", err)
	}
}

func TestHashWaitDoesNotHoldSQLite(t *testing.T) {
	f := newFixture(t)
	p := f.s.passwords
	for i := 0; i < cap(p.workers); i++ {
		p.workers <- struct{}{}
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	done := make(chan error, 1)
	go func() { _, err := f.s.Register(ctx, "BlockedUser", "Blocked", testPassword); done <- err }()
	deadline := time.Now().Add(time.Second)
	for len(p.queue) == 0 && time.Now().Before(deadline) {
		time.Sleep(time.Millisecond)
	}
	if len(p.queue) == 0 {
		t.Fatal("hash did not queue")
	}
	probe, stop := context.WithTimeout(context.Background(), time.Second)
	defer stop()
	var n int
	if err := f.store.db.QueryRowContext(probe, `SELECT COUNT(*) FROM users`).Scan(&n); err != nil {
		t.Fatal("hash blocked DB", err)
	}
	cancel()
	if err := <-done; !errors.Is(err, context.Canceled) {
		t.Fatal(err)
	}
	for len(p.workers) > 0 {
		<-p.workers
	}
}

func TestThrottleMemoryAndSpoofedProxyHeaders(t *testing.T) {
	f := newFixture(t)
	now := f.s.now()
	for i := 0; i < 9000; i++ {
		f.s.throttle.allow(fmt.Sprint(i), "user", false, now)
	}
	if len(f.s.throttle.ips) > 8192 {
		t.Fatal("unbounded IP map")
	}
	r := httptest.NewRequest("GET", "/", nil)
	r.RemoteAddr = "192.0.2.1:1234"
	r.Header.Set("X-Forwarded-For", "203.0.113.1")
	if remoteIP(r) != "192.0.2.1" {
		t.Fatal("trusted spoofed proxy header")
	}
}
