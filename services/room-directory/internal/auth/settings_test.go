package auth

import (
	"context"
	"encoding/json"
	"strings"
	"testing"
)

func TestAccountSettingsCASAndScope(t *testing.T) {
	f := newFixture(t)
	f.user(t)
	a := f.login(t)
	call := func(method, body, token string) int {
		return f.request(method, "/me/settings", body, token, "127.0.0.1").Code
	}
	if call("GET", "", "") != 401 || a.SettingsRevision != 0 {
		t.Fatal("initial authorization")
	}
	w := f.request("GET", "/me/settings", "", a.AccessToken, "127.0.0.1")
	body := w.Body.String()
	if w.Code != 200 || !strings.Contains(body, `"revision":0`) {
		t.Fatal("initial defaults")
	}
	for _, bad := range []string{strings.Replace(body, "{", `{"userId":"other",`, 1), strings.Replace(body, `"fov":60`, `"vsync":true`, 1), strings.Replace(body, "60", "101", 1), strings.Replace(body, "60", "1e400", 1), strings.Replace(body, "/w", "/tab", 1), strings.Replace(body, "/w", "/s", 1), strings.Replace(body, "/w", "/j", 1), strings.Replace(body, `"schemaVersion":1`, `"schemaVersion":2`, 1), body + strings.Repeat(" ", 9000)} {
		if call("PUT", bad, a.AccessToken) != 400 {
			t.Fatal("invalid settings accepted")
		}
	}
	results := make(chan int, 2)
	for i := 0; i < 2; i++ {
		go func() { results <- call("PUT", strings.Replace(body, "60", "84", 1), a.AccessToken) }()
	}
	x, y := <-results, <-results
	if !(x == 200 && y == 409 || y == 200 && x == 409) {
		t.Fatal(x, y)
	}
	if f.login(t).SettingsRevision != 1 {
		t.Fatal("login revision")
	}
	if _, err := f.s.Register(context.Background(), "Second", "Two", testPassword); err != nil {
		t.Fatal(err)
	}
	b, err := f.s.Login(context.Background(), "Second", testPassword, "second")
	if err != nil || b.SettingsRevision != 0 {
		t.Fatal("owner separation")
	}
	if err = f.store.migrate(context.Background()); err != nil {
		t.Fatal(err)
	}
	w = f.request("GET", "/me/settings", "", a.AccessToken, "127.0.0.1")
	if !strings.Contains(w.Body.String(), `"fov":84`) || call("PUT", w.Body.String(), a.AccessToken) != 200 || f.login(t).SettingsRevision != 2 {
		t.Fatal("persist/update")
	}
}
func TestLanAdmissionBoundToChallengeAndVerifiedSession(t *testing.T) {
	f := newFixture(t)
	u := f.user(t)
	a := f.login(t)
	host, err := f.s.Register(context.Background(), "LanHost", "Host", testPassword)
	if err != nil {
		t.Fatal(err)
	}
	hostTok, err := f.s.Login(context.Background(), "LanHost", testPassword, "host")
	if err != nil {
		t.Fatal(err)
	}
	other, err := f.s.Register(context.Background(), "OtherHost", "Other", testPassword)
	if err != nil {
		t.Fatal(err)
	}
	otherTok, err := f.s.Login(context.Background(), "OtherHost", testPassword, "other")
	if err != nil || other.ID == host.ID {
		t.Fatal(err)
	}
	const challenge = "01234567890123456789012345678901"
	issueReq := `{"challenge":"` + challenge + `","hostUserId":"` + host.ID + `"}`
	issue := func(token string) string {
		w := f.request("POST", "/v1/auth/lan-proof", issueReq, token, "127.0.0.1")
		var ticket struct{ Ticket string }
		if w.Code != 200 || json.Unmarshal(w.Body.Bytes(), &ticket) != nil || len(ticket.Ticket) != 43 {
			t.Fatalf("issue failed: code=%d body=%s", w.Code, w.Body.String())
		}
		return `{"challenge":"` + challenge + `","ticket":"` + ticket.Ticket + `"}`
	}
	if f.request("POST", "/v1/auth/lan-proof", issueReq, "", "127.0.0.1").Code != 401 {
		t.Fatal("unsigned issue")
	}
	if f.request("POST", "/v1/auth/lan-proof", `{"challenge":"`+challenge+`","hostUserId":"missing-host"}`, a.AccessToken, "127.0.0.1").Code != 400 {
		t.Fatal("unknown host accepted")
	}
	consume := func(body, token string) int {
		w := f.request("POST", "/v1/auth/lan-consume", body, token, "127.0.0.1")
		if w.Code == 200 && !strings.Contains(w.Body.String(), u.ID) {
			t.Fatal("wrong identity")
		}
		return w.Code
	}
	proof := issue(a.AccessToken)
	// Unauthenticated consumer, wrong-host consumer, challenge mismatch, extra fields, valid consume, replay.
	if consume(proof, "") != 401 {
		t.Fatal("unauthenticated consumer")
	}
	if consume(proof, otherTok.AccessToken) != 403 {
		t.Fatal("wrong host consumer accepted")
	}
	if consume(strings.Replace(proof, "0123", "5123", 1), hostTok.AccessToken) != 403 ||
		consume(strings.Replace(proof, "{", `{"userId":"fake",`, 1), hostTok.AccessToken) != 400 ||
		consume(proof, hostTok.AccessToken) != 200 ||
		consume(proof, hostTok.AccessToken) != 403 {
		t.Fatal("binding/replay")
	}
	// Concurrent redemption: exactly one 200 and one 403.
	proof = issue(a.AccessToken)
	race := make(chan int, 2)
	for i := 0; i < 2; i++ {
		go func() { race <- consume(proof, hostTok.AccessToken) }()
	}
	r1, r2 := <-race, <-race
	if !(r1 == 200 && r2 == 403 || r1 == 403 && r2 == 200) {
		t.Fatalf("concurrent redemption: %d %d", r1, r2)
	}
	// Expiry (+11s > 10s TTL).
	proof = issue(a.AccessToken)
	f.clock.Add(11)
	if consume(proof, hostTok.AccessToken) != 403 {
		t.Fatal("expiry")
	}
	// Revoked client session rejected on consume.
	a2 := f.login(t)
	proof = issue(a2.AccessToken)
	if err := f.s.Logout(context.Background(), a2.AccessToken); err != nil {
		t.Fatal(err)
	}
	if consume(proof, hostTok.AccessToken) != 403 {
		t.Fatal("revoked session accepted")
	}
	// Disabled client account rejected on consume.
	a3 := f.login(t)
	proof = issue(a3.AccessToken)
	if _, err := f.store.db.ExecContext(context.Background(), `UPDATE users SET status='disabled' WHERE id=?`, u.ID); err != nil {
		t.Fatal(err)
	}
	if consume(proof, hostTok.AccessToken) != 403 {
		t.Fatal("disabled account accepted")
	}
}
