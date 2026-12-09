package directory

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"smallarena/room-directory/internal/identity"
)

func TestHeartbeatReportsAuthoritativeAllocationGeneration(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user-owner", "")
	w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers", OwnerPending: true}, "secret")
	var assignment Assignment
	if err := json.Unmarshal(w.Body.Bytes(), &assignment); err != nil || assignment.AllocationGeneration != a.AllocationGeneration {
		t.Fatal(w.Code, w.Body, err)
	}
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 200 {
		t.Fatal(w.Code, w.Body)
	}
	w = request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers", CurrentPlayers: 1}, "secret")
	if err := json.Unmarshal(w.Body.Bytes(), &assignment); err != nil || assignment.AllocationGeneration != a.AllocationGeneration || assignment.Allocated {
		t.Fatal(w.Code, w.Body, err)
	}
}

func TestHeartbeatReceiptReleaseIsAuthenticatedIdempotentAndGenerationFenced(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user-owner", "")
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 200 {
		t.Fatal(w.Code, w.Body)
	}
	hash := sha256.Sum256([]byte(a.AdmissionTicket))
	release := AdmissionRelease{TicketHash: hex.EncodeToString(hash[:]), AllocationGeneration: a.AllocationGeneration}
	body := Heartbeat{State: "WaitingForPlayers", CurrentPlayers: 1, ReleasedAdmissions: []AdmissionRelease{release}}
	if w := request(t, New("", nil, 0, 0).Handler(), "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", body, ""); w.Code != 401 {
		t.Fatal("receipt release must fail closed without a management secret", w.Code)
	}
	if w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", body, "wrong"); w.Code != 401 {
		t.Fatal(w.Code)
	}
	body.ReleasedAdmissions[0].AllocationGeneration++
	request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", body, "secret")
	if len(f.s.rooms[a.RoomID].users) != 1 {
		t.Fatal("stale release removed active membership")
	}
	body.ReleasedAdmissions[0].AllocationGeneration = a.AllocationGeneration
	for i := 0; i < 2; i++ {
		if w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", body, "secret"); w.Code != 200 {
			t.Fatal(w.Code, w.Body)
		}
	}
	if len(f.s.rooms[a.RoomID].users) != 0 || len(f.s.quotas) != 0 {
		t.Fatal("departure retained quota/membership")
	}
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 401 {
		t.Fatal("receipt release resurrected consumed ticket", w.Code)
	}
}

func TestReceiptReleaseCancelsLateUnprocessedConsumption(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user-owner", "")
	hash := sha256.Sum256([]byte(a.AdmissionTicket))
	body := Heartbeat{State: "WaitingForPlayers", ReleasedAdmissions: []AdmissionRelease{{TicketHash: hex.EncodeToString(hash[:]), AllocationGeneration: a.AllocationGeneration}}}
	if w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", body, "secret"); w.Code != 200 {
		t.Fatal(w.Code, w.Body)
	}
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 401 {
		t.Fatal("late consumption accepted cancelled proof", w.Code)
	}
	if len(f.s.quotas) != 0 {
		t.Fatal("cancelled owner retained quota")
	}
}

func TestRejectedReplayCannotReleaseOriginalAdmission(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user-owner", "")
	attempt := strings.Repeat("a", 32)
	body := ticketBody(a, a.AdmissionTicket)
	body["admissionAttemptId"] = attempt
	if w := request(t, f.h, "POST", "/v1/internal/tickets/consume", body, "secret"); w.Code != 200 {
		t.Fatal(w.Code, w.Body)
	}
	body["admissionAttemptId"] = strings.Repeat("b", 32)
	if w := request(t, f.h, "POST", "/v1/internal/tickets/consume", body, "secret"); w.Code != 401 {
		t.Fatal(w.Code)
	}
	hash := sha256.Sum256([]byte(a.AdmissionTicket))
	release := AdmissionRelease{TicketHash: hex.EncodeToString(hash[:]), AllocationGeneration: a.AllocationGeneration, AdmissionAttemptID: strings.Repeat("b", 32)}
	heartbeat := Heartbeat{State: "WaitingForPlayers", CurrentPlayers: 1, ReleasedAdmissions: []AdmissionRelease{release}}
	request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", heartbeat, "secret")
	if len(f.s.rooms[a.RoomID].users) != 1 {
		t.Fatal("rejected replay released the admitted user's membership")
	}
	heartbeat.ReleasedAdmissions[0].AdmissionAttemptID = attempt
	request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", heartbeat, "secret")
	if len(f.s.rooms[a.RoomID].users) != 0 {
		t.Fatal("original admission receipt failed to release membership")
	}
}

type testUsers struct{}

type authFunction func(context.Context, string) (identity.User, error)

func (f authFunction) AuthenticateAccessToken(ctx context.Context, token string) (identity.User, error) {
	return f(ctx, token)
}

func (testUsers) AuthenticateAccessToken(_ context.Context, token string) (identity.User, error) {
	if token != "user" && !strings.HasPrefix(token, "user-") {
		return identity.User{}, errors.New("invalid")
	}
	return identity.User{ID: token, Username: "name-" + token, DisplayName: "Player " + token, AuthSessionID: "session-" + token}, nil
}

type ticketFixture struct {
	s     *Registry
	h     http.Handler
	clock atomic.Int64
	room  Registration
}

func newTicketFixture(t *testing.T) *ticketFixture {
	t.Helper()
	f := &ticketFixture{room: fixture(0)}
	f.clock.Store(1000)
	f.s = New("secret", func() time.Time { return time.Unix(f.clock.Load(), 0) }, time.Hour, 2*time.Second, testUsers{})
	f.h = f.s.Handler()
	if w := request(t, f.h, "POST", "/v1/rooms/register", f.room, "secret"); w.Code != 200 {
		t.Fatal(w.Code)
	}
	return f
}
func (f *ticketFixture) allocate(t *testing.T, user, key string) Allocation {
	t.Helper()
	done := make(chan *httptest.ResponseRecorder, 1)
	go func() {
		r := httptest.NewRequest("POST", "/v1/rooms/allocate", strings.NewReader(`{"protocolVersion":5}`))
		r.Header.Set("Authorization", "Bearer "+user)
		if key != "" {
			r.Header.Set("Idempotency-Key", key)
		}
		w := httptest.NewRecorder()
		f.h.ServeHTTP(w, r)
		done <- w
	}()
	deadline := time.Now().Add(time.Second)
	for time.Now().Before(deadline) {
		f.s.mu.RLock()
		room := f.s.rooms[f.room.RoomID]
		ready := room != nil && room.lease != nil
		f.s.mu.RUnlock()
		if ready {
			break
		}
		time.Sleep(time.Millisecond)
	}
	w := request(t, f.h, "POST", "/v1/rooms/"+f.room.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers"}, "secret")
	var assignment Assignment
	if err := json.Unmarshal(w.Body.Bytes(), &assignment); err != nil || !assignment.Allocated {
		t.Fatal("no assignment", err, w.Code)
	}
	w = request(t, f.h, "POST", "/v1/rooms/"+f.room.RoomID+"/allocation-ack", map[string]string{"ownerKeyVerifier": assignment.OwnerKeyVerifier}, "secret")
	if w.Code != 200 {
		t.Fatal(w.Code)
	}
	select {
	case w = <-done:
	case <-time.After(3 * time.Second):
		t.Fatal("allocation hung")
	}
	var a Allocation
	if err := json.Unmarshal(w.Body.Bytes(), &a); err != nil || w.Code != 200 {
		t.Fatal(w.Code, w.Body, err)
	}
	return a
}
func ticketBody(a Allocation, raw string) map[string]any {
	return map[string]any{"ticket": raw, "roomId": a.RoomID, "allocationGeneration": a.AllocationGeneration, "protocolVersion": 5}
}
func consume(t *testing.T, f *ticketFixture, a Allocation, raw string) *httptest.ResponseRecorder {
	t.Helper()
	return request(t, f.h, "POST", "/v1/internal/tickets/consume", ticketBody(a, raw), "secret")
}
func (f *ticketFixture) occupied(t *testing.T) Allocation {
	a := f.allocate(t, "user", "owner-request")
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 200 {
		t.Fatal(w.Code, w.Body)
	}
	w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{CurrentPlayers: 1, State: "WaitingForPlayers"}, "secret")
	if w.Code != 200 {
		t.Fatal(w.Code)
	}
	return a
}
func issue(t *testing.T, f *ticketFixture, user string) TicketResponse {
	t.Helper()
	w := request(t, f.h, "POST", "/v1/rooms/"+f.room.RoomID+"/tickets", map[string]int{"protocolVersion": 5}, user)
	var result TicketResponse
	if err := json.Unmarshal(w.Body.Bytes(), &result); err != nil || w.Code != 201 {
		t.Fatal(w.Code, w.Body, err)
	}
	return result
}
func TestAllocationAndTicketsRequireUserAuthentication(t *testing.T) {
	f := newTicketFixture(t)
	for _, path := range []string{"/v1/rooms/allocate", "/v1/rooms/" + f.room.RoomID + "/tickets"} {
		for _, token := range []string{"", "invalid", "secret"} {
			w := request(t, f.h, "POST", path, map[string]int{"protocolVersion": 5}, token)
			if w.Code != 401 {
				t.Fatal(path, w.Code)
			}
		}
	}
}
func TestOwnerTicketClaimsAndSingleConsumption(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user", "key-1")
	if len(a.AdmissionTicket) != 43 || a.AllocationGeneration == 0 || a.ExpiresInSeconds != 30 || a.LeaseExpiresInSeconds != 30 {
		t.Fatal("invalid allocation metadata")
	}
	f.s.mu.RLock()
	stored := f.s.tickets[sha256.Sum256([]byte(a.AdmissionTicket))]
	f.s.mu.RUnlock()
	if stored == nil || stored.principal.AuthSessionID != "session-user" {
		t.Fatal("ticket not bound to authenticated session")
	}
	w := consume(t, f, a, a.AdmissionTicket)
	var claims Principal
	if err := json.Unmarshal(w.Body.Bytes(), &claims); err != nil || w.Code != 200 {
		t.Fatal(w.Code, err)
	}
	if claims != (Principal{"user", "name-user", "Player user", "session-user"}) {
		t.Fatal("wrong verified identity")
	}
	if w.Header().Get("Cache-Control") != "no-store" || strings.Contains(w.Body.String(), "ownerKey") || strings.Contains(w.Body.String(), "accessToken") {
		t.Fatal("sensitive/cached response")
	}
	if w = consume(t, f, a, a.AdmissionTicket); w.Code != 401 && w.Code != 409 {
		t.Fatal("replay accepted")
	}
}
func TestTicketBindingAndManagementAuthentication(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user", "key")
	for _, token := range []string{"", "bad", "user"} {
		w := request(t, f.h, "POST", "/v1/internal/tickets/consume", ticketBody(a, a.AdmissionTicket), token)
		if w.Code != 401 {
			t.Fatal(w.Code)
		}
	}
	for _, field := range []string{"roomId", "allocationGeneration", "protocolVersion"} {
		b := ticketBody(a, a.AdmissionTicket)
		switch field {
		case "roomId":
			b[field] = strings.Repeat("f", 32)
		case "allocationGeneration":
			b[field] = a.AllocationGeneration + 1
		case "protocolVersion":
			b[field] = 6
		}
		if w := request(t, f.h, "POST", "/v1/internal/tickets/consume", b, "secret"); w.Code != 409 {
			t.Fatal(field, w.Code)
		}
	}
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 200 {
		t.Fatal("invalid request consumed valid ticket", w.Code)
	}
	s := New("", nil, 0, 0, testUsers{})
	if w := request(t, s.Handler(), "POST", "/v1/internal/tickets/consume", ticketBody(a, a.AdmissionTicket), ""); w.Code != 401 {
		t.Fatal("empty management secret opened new endpoint")
	}
}
func TestConcurrentConsumeOneWinnerAndDuplicateUser(t *testing.T) {
	f := newTicketFixture(t)
	a := f.occupied(t)
	j := issue(t, f, "user-joiner")
	var wg sync.WaitGroup
	var winners atomic.Int32
	for i := 0; i < 24; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			w := consume(t, f, a, j.Ticket)
			if w.Code == 200 {
				winners.Add(1)
			} else if w.Code != 401 && w.Code != 409 {
				t.Error(w.Code)
			}
		}()
	}
	wg.Wait()
	if winners.Load() != 1 {
		t.Fatal("consume winners", winners.Load())
	}
	if w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/tickets", map[string]int{"protocolVersion": 5}, "user-joiner"); w.Code != 409 {
		t.Fatal("duplicate user accepted")
	}
	// Even an independently minted proof cannot admit an already-active user twice.
	f.s.mu.Lock()
	raw, _, err := f.s.newTicketLocked(Principal{"user-joiner", "name", "display", "session-user-joiner"}, f.s.rooms[a.RoomID], false)
	f.s.mu.Unlock()
	if err != nil {
		t.Fatal(err)
	}
	if w := consume(t, f, a, raw); w.Code != 409 {
		t.Fatal("duplicate user consume", w.Code)
	}
}
func TestIdempotencyReturnsSameAllocationAndTicket(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user", "retry-key")
	r := httptest.NewRequest("POST", "/v1/rooms/allocate", strings.NewReader(`{"protocolVersion":5}`))
	r.Header.Set("Authorization", "Bearer user")
	r.Header.Set("Idempotency-Key", "retry-key")
	w := httptest.NewRecorder()
	f.h.ServeHTTP(w, r)
	var b Allocation
	if err := json.Unmarshal(w.Body.Bytes(), &b); err != nil || w.Code != 200 || a != b {
		t.Fatal("idempotency changed allocation", w.Code, err)
	}
	if w := request(t, f.h, "POST", "/v1/rooms/allocate", map[string]int{"protocolVersion": 5}, "user"); w.Code != 409 {
		t.Fatal("quota bypass")
	}
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 200 {
		t.Fatal(w.Code)
	}
}
func TestReservationExpiryReleasesQuotaAndFencesGeneration(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user", "first")
	f.clock.Add(30)
	f.s.Sweep()
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 401 {
		t.Fatal("expired owner admitted", w.Code)
	}
	f.s.mu.RLock()
	_, quota := f.s.quotas["user"]
	f.s.mu.RUnlock()
	if quota {
		t.Fatal("abandoned quota leaked")
	}
	b := f.allocate(t, "user", "second")
	if b.AllocationGeneration <= a.AllocationGeneration {
		t.Fatal("generation did not advance")
	}
	bad := ticketBody(b, b.AdmissionTicket)
	bad["allocationGeneration"] = a.AllocationGeneration
	if w := request(t, f.h, "POST", "/v1/internal/tickets/consume", bad, "secret"); w.Code != 409 {
		t.Fatal("stale generation admitted")
	}
}
func TestJoinerExpiryCapacityAndQuota(t *testing.T) {
	f := newTicketFixture(t)
	a := f.occupied(t)
	first := issue(t, f, "user-one")
	issue(t, f, "user-two")
	issue(t, f, "user-three")
	if w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/tickets", map[string]int{"protocolVersion": 5}, "user-four"); w.Code != 409 {
		t.Fatal("pending tickets exceeded capacity")
	}
	f.clock.Add(31)
	f.s.Sweep()
	if w := consume(t, f, a, first.Ticket); w.Code != 401 {
		t.Fatal("expired joiner admitted")
	}
	fresh := issue(t, f, "user-one")
	if fresh.Ticket == first.Ticket {
		t.Fatal("reused entropy")
	}
	if w := request(t, f.h, "POST", "/v1/rooms/allocate", map[string]int{"protocolVersion": 5}, "user-one"); w.Code != 409 {
		t.Fatal("pending joiner escaped quota")
	}
}
func TestRoomCleanupReleasesMembershipTicketsAndQuotas(t *testing.T) {
	for _, mode := range []string{"delete", "idle", "ttl"} {
		t.Run(mode, func(t *testing.T) {
			f := newTicketFixture(t)
			a := f.occupied(t)
			j := issue(t, f, "user-joiner")
			switch mode {
			case "delete":
				request(t, f.h, "DELETE", "/v1/rooms/"+a.RoomID, nil, "secret")
			case "idle":
				request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{State: "Idle"}, "secret")
			case "ttl":
				f.clock.Add(3600)
				f.s.Sweep()
			}
			f.s.mu.RLock()
			q, tickets := len(f.s.quotas), len(f.s.tickets)
			f.s.mu.RUnlock()
			if q != 0 || tickets != 0 {
				t.Fatal("cleanup leaked quotas/tickets", q, tickets)
			}
			if w := consume(t, f, a, j.Ticket); w.Code != 401 {
				t.Fatal("room cleanup retained admission proof")
			}
		})
	}
}
func TestConcurrentSameUserAllocationQuota(t *testing.T) {
	f := newTicketFixture(t)
	f.s.ackWait = time.Millisecond
	second := fixture(0)
	second.RoomID = strings.Repeat("a", 32)
	second.RoomCode = "ZZZ999"
	request(t, f.h, "POST", "/v1/rooms/register", second, "secret")
	var wg sync.WaitGroup
	var reserved atomic.Int32
	for i := 0; i < 12; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			w := request(t, f.h, "POST", "/v1/rooms/allocate", map[string]int{"protocolVersion": 5}, "user")
			if w.Code == 503 {
				reserved.Add(1)
			} else if w.Code != 409 {
				t.Error(w.Code)
			}
		}()
	}
	wg.Wait()
	if reserved.Load() != 1 {
		t.Fatal("same user reserved multiple rooms", reserved.Load())
	}
}
func TestTicketJSONAndIdempotencyValidation(t *testing.T) {
	f := newTicketFixture(t)
	for _, key := range []string{"", strings.Repeat("x", 129), "bad\tkey"} {
		r := httptest.NewRequest("POST", "/v1/rooms/allocate", strings.NewReader(`{"protocolVersion":5}`))
		r.Header.Set("Authorization", "Bearer user")
		r.Header.Set("Idempotency-Key", key)
		w := httptest.NewRecorder()
		f.h.ServeHTTP(w, r)
		if w.Code != 400 {
			t.Fatal("invalid idempotency", fmt.Sprintf("%q", key), w.Code)
		}
	}
	for _, path := range []string{"/v1/rooms/allocate", "/v1/rooms/" + f.room.RoomID + "/tickets", "/v1/internal/tickets/consume"} {
		for _, body := range []string{`{"unknown":true}`, `{} {}`, strings.Repeat("x", 8193)} {
			r := httptest.NewRequest("POST", path, strings.NewReader(body))
			token := "user"
			if strings.Contains(path, "internal") {
				token = "secret"
			}
			r.Header.Set("Authorization", "Bearer "+token)
			w := httptest.NewRecorder()
			f.h.ServeHTTP(w, r)
			if w.Code != 400 {
				t.Fatal(path, w.Code)
			}
		}
	}
}

func TestUserAuthenticationDoesNotHoldRegistryLock(t *testing.T) {
	f := newTicketFixture(t)
	f.s.ackWait = time.Millisecond
	var called bool
	f.s.SetUserAuthenticator(authFunction(func(ctx context.Context, token string) (identity.User, error) {
		called = true
		if !f.s.mu.TryLock() {
			return identity.User{}, errors.New("registry locked during authentication")
		}
		f.s.mu.Unlock()
		return (testUsers{}).AuthenticateAccessToken(ctx, token)
	}))
	w := request(t, f.h, "POST", "/v1/rooms/allocate", map[string]int{"protocolVersion": 5}, "user")
	if !called || w.Code != 503 {
		t.Fatal("authentication under registry lock", w.Code)
	}
}

func TestConcurrentIdempotentRequestsSharePendingAllocation(t *testing.T) {
	f := newTicketFixture(t)
	responses := make(chan *httptest.ResponseRecorder, 8)
	for i := 0; i < 8; i++ {
		go func() {
			r := httptest.NewRequest("POST", "/v1/rooms/allocate", strings.NewReader(`{"protocolVersion":5}`))
			r.Header.Set("Authorization", "Bearer user")
			r.Header.Set("Idempotency-Key", "same-key")
			w := httptest.NewRecorder()
			f.h.ServeHTTP(w, r)
			responses <- w
		}()
	}
	deadline := time.Now().Add(time.Second)
	var assignment Assignment
	for time.Now().Before(deadline) {
		w := request(t, f.h, "POST", "/v1/rooms/"+f.room.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers"}, "secret")
		if err := json.Unmarshal(w.Body.Bytes(), &assignment); err != nil {
			t.Fatal(err)
		}
		if assignment.Allocated {
			break
		}
		time.Sleep(time.Millisecond)
	}
	if !assignment.Allocated {
		t.Fatal("missing assignment")
	}
	if w := request(t, f.h, "POST", "/v1/rooms/"+f.room.RoomID+"/allocation-ack", map[string]string{"ownerKeyVerifier": assignment.OwnerKeyVerifier}, "secret"); w.Code != 200 {
		t.Fatal(w.Code)
	}
	var original Allocation
	for i := 0; i < 8; i++ {
		select {
		case w := <-responses:
			var a Allocation
			if err := json.Unmarshal(w.Body.Bytes(), &a); err != nil || w.Code != 200 {
				t.Fatal(w.Code, err)
			}
			if i == 0 {
				original = a
			} else if original != a {
				t.Fatal("retry returned another allocation/ticket")
			}
		case <-time.After(3 * time.Second):
			t.Fatal("retry blocked")
		}
	}
	f.s.mu.RLock()
	defer f.s.mu.RUnlock()
	if len(f.s.tickets) != 1 || len(f.s.quotas) != 1 || f.s.nextGeneration != 1 {
		t.Fatal("duplicate reservation")
	}
}

func TestIdempotencyScopeAndCrossRoomQuota(t *testing.T) {
	f := newTicketFixture(t)
	first := f.allocate(t, "user", "shared-key")
	second := fixture(0)
	second.RoomID = strings.Repeat("b", 32)
	second.RoomCode = "ZZZ999"
	request(t, f.h, "POST", "/v1/rooms/register", second, "secret")
	f.room = second
	b := f.allocate(t, "user-other", "shared-key")
	if first.RoomID == b.RoomID {
		t.Fatal("idempotency key leaked across users")
	}
	if w := request(t, f.h, "POST", "/v1/rooms/"+b.RoomID+"/tickets", map[string]int{"protocolVersion": 5}, "user"); w.Code != 409 {
		t.Fatal("cross-room quota escaped", w.Code)
	}
	// Re-registering the same room ID must not resurrect an earlier generation.
	request(t, f.h, "DELETE", "/v1/rooms/"+b.RoomID, nil, "secret")
	request(t, f.h, "POST", "/v1/rooms/register", second, "secret")
	c := f.allocate(t, "user-other", "new-key")
	if c.AllocationGeneration <= b.AllocationGeneration {
		t.Fatal("generation reused after room removal")
	}
	if w := consume(t, f, b, b.AdmissionTicket); w.Code != 401 {
		t.Fatal("previous epoch proof accepted")
	}
}

func TestIdleRoomCannotBypassOwnerAllocationViaJoinerTicket(t *testing.T) {
	f := newTicketFixture(t)
	a := f.occupied(t)
	request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers"}, "secret")
	w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/tickets", map[string]int{"protocolVersion": 5}, "user-joiner")
	if w.Code != 409 {
		t.Fatal("idle pool room accepted joiner without owner allocation", w.Code)
	}
}
