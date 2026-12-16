package directory

import (
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
	"time"

	"smallarena/room-directory/internal/identity"
)

type stubVisibilityAuth struct {
	users map[string]identity.User
}

func (a stubVisibilityAuth) AuthenticateAccessToken(_ context.Context, token string) (identity.User, error) {
	if u, ok := a.users[token]; ok {
		return u, nil
	}
	return identity.User{}, http.ErrNoCookie
}

func TestVisibilityAllocation_PublicAndPrivateListingResolutionAndReclamation(t *testing.T) {
	now := time.Date(2026, 12, 15, 12, 0, 0, 0, time.UTC)
	var mu sync.Mutex
	clock := func() time.Time { mu.Lock(); defer mu.Unlock(); return now }
	users := stubVisibilityAuth{users: map[string]identity.User{
		"owner-token":  {ID: "u-owner", Username: "owner", DisplayName: "Owner", AuthSessionID: "s-owner"},
		"joiner-token": {ID: "u-joiner", Username: "joiner", DisplayName: "Joiner", AuthSessionID: "s-joiner"},
	}}
	reg := New("mgmt-secret", clock, 15*time.Second, 2*time.Second, users)
	h := reg.Handler()

	pubReg := fixture(0)
	pubReg.RoomID = "11111111111111111111111111111111"
	pubReg.RoomCode = "PUB234"
	pubReg.RoomName = "Default Server"
	if w := request(t, h, "POST", "/v1/rooms/register", pubReg, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("register pub: %d %s", w.Code, w.Body.String())
	}

	privReg := fixture(0)
	privReg.RoomID = "22222222222222222222222222222222"
	privReg.RoomCode = "PRV567"
	privReg.RoomName = "Default Server 2"
	if w := request(t, h, "POST", "/v1/rooms/register", privReg, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("register priv: %d %s", w.Code, w.Body.String())
	}

	// Reject invalid visibility and invalid custom room name.
	if w := request(t, h, "POST", "/v1/rooms/allocate", map[string]any{"protocolVersion": 5, "visibility": "secret"}, "owner-token"); w.Code != 400 {
		t.Fatalf("expected 400 for invalid visibility, got %d", w.Code)
	}
	if w := request(t, h, "POST", "/v1/rooms/allocate", map[string]any{"protocolVersion": 5, "visibility": "private", "roomName": strings.Repeat("A", 33)}, "owner-token"); w.Code != 400 {
		t.Fatalf("expected 400 for long room name, got %d", w.Code)
	}

	// Allocate a Private room with custom room name; ack asynchronously via dedicated heartbeat.
	var allocResp *httptest.ResponseRecorder
	done := make(chan struct{})
	go func() {
		defer close(done)
		allocResp = request(t, h, "POST", "/v1/rooms/allocate", map[string]any{
			"protocolVersion": 5,
			"visibility":      "private",
			"roomName":        "Secret Beans",
		}, "owner-token")
	}()

	var assigned Assignment
	deadline := time.Now().Add(2 * time.Second)
	for time.Now().Before(deadline) {
		hb := request(t, h, "POST", "/v1/rooms/"+pubReg.RoomID+"/heartbeat", Heartbeat{CurrentPlayers: 0, State: "WaitingForPlayers"}, "mgmt-secret")
		if hb.Code == 200 {
			_ = json.Unmarshal(hb.Body.Bytes(), &assigned)
			if assigned.Allocated {
				break
			}
		}
		time.Sleep(5 * time.Millisecond)
	}
	if !assigned.Allocated || assigned.Visibility != "private" || assigned.RoomName != "Secret Beans" {
		t.Fatalf("unexpected assignment: %+v", assigned)
	}
	if w := request(t, h, "POST", "/v1/rooms/"+pubReg.RoomID+"/allocation-ack", map[string]string{"ownerKeyVerifier": assigned.OwnerKeyVerifier}, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("ack failed: %d", w.Code)
	}
	<-done
	if allocResp.Code != 200 {
		t.Fatalf("allocate private failed: %d %s", allocResp.Code, allocResp.Body.String())
	}
	var alloc Allocation
	if err := json.Unmarshal(allocResp.Body.Bytes(), &alloc); err != nil {
		t.Fatal(err)
	}
	if alloc.Visibility != "private" || alloc.RoomName != "Secret Beans" || alloc.RoomCode != "PUB234" {
		t.Fatalf("unexpected allocation payload: %+v", alloc)
	}

	// Owner consumes ticket and server reports 1 active player.
	if w := request(t, h, "POST", "/v1/internal/tickets/consume", map[string]any{
		"ticket":               alloc.AdmissionTicket,
		"roomId":               alloc.RoomID,
		"allocationGeneration": alloc.AllocationGeneration,
		"protocolVersion":      5,
	}, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("consume owner ticket failed: %d %s", w.Code, w.Body.String())
	}
	if w := request(t, h, "POST", "/v1/rooms/"+alloc.RoomID+"/heartbeat", Heartbeat{CurrentPlayers: 1, State: "WaitingForPlayers"}, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("heartbeat failed: %d", w.Code)
	}

	// Private room must NEVER appear in GET /v1/rooms public listing.
	listResp := request(t, h, "GET", "/v1/rooms", nil, "")
	if listResp.Code != 200 {
		t.Fatalf("list failed: %d", listResp.Code)
	}
	var listed struct {
		Rooms []Room `json:"rooms"`
	}
	_ = json.Unmarshal(listResp.Body.Bytes(), &listed)
	if len(listed.Rooms) != 0 {
		t.Fatalf("private room leaked into public list: %+v", listed.Rooms)
	}

	// Exact code resolution MUST resolve the active Private room and preserve authenticated ticket admission.
	resolveResp := request(t, h, "GET", "/v1/rooms/code/pub234", nil, "")
	if resolveResp.Code != 200 {
		t.Fatalf("resolve private room failed: %d %s", resolveResp.Code, resolveResp.Body.String())
	}
	var resolved Room
	_ = json.Unmarshal(resolveResp.Body.Bytes(), &resolved)
	if resolved.RoomID != alloc.RoomID || resolved.Visibility != "private" || resolved.RoomName != "Secret Beans" {
		t.Fatalf("unexpected resolved room: %+v", resolved)
	}

	// Unauthenticated join ticket request must be rejected.
	if w := request(t, h, "POST", "/v1/rooms/"+alloc.RoomID+"/tickets", map[string]int{"protocolVersion": 5}, ""); w.Code != 401 {
		t.Fatalf("expected 401 for unauthenticated ticket request, got %d", w.Code)
	}
	// Knowing the internal room ID and having a valid account is not Private admission proof.
	for _, code := range []string{"", "BAD234"} {
		denied := request(t, h, "POST", "/v1/rooms/"+alloc.RoomID+"/tickets", map[string]any{"protocolVersion": 5, "roomCode": code}, "joiner-token")
		if denied.Code != 403 || !strings.Contains(denied.Body.String(), "room_code_required") {
			t.Fatalf("private bypass: %d", denied.Code)
		}
		reg.mu.RLock()
		_, reserved := reg.quotas["u-joiner"]
		count := len(reg.tickets)
		reg.mu.RUnlock()
		if reserved || count != 0 {
			t.Fatal("Rejected code created quota or admission ticket")
		}
	}
	// The correct normalized code authorizes a single-use ticket, not repeat admission.
	joinTicketResp := request(t, h, "POST", "/v1/rooms/"+alloc.RoomID+"/tickets", map[string]any{"protocolVersion": 5, "roomCode": " pub234 "}, "joiner-token")
	if joinTicketResp.Code != 201 {
		t.Fatalf("expected 201 for authenticated private join ticket, got %d %s", joinTicketResp.Code, joinTicketResp.Body.String())
	}

	var joined TicketResponse
	if err := json.Unmarshal(joinTicketResp.Body.Bytes(), &joined); err != nil {
		t.Fatal(err)
	}
	consume := map[string]any{"ticket": joined.Ticket, "roomId": alloc.RoomID, "allocationGeneration": alloc.AllocationGeneration, "protocolVersion": 5}
	if w := request(t, h, "POST", "/v1/internal/tickets/consume", consume, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("consume private: %d", w.Code)
	}
	if w := request(t, h, "POST", "/v1/internal/tickets/consume", consume, "mgmt-secret"); w.Code != 401 {
		t.Fatalf("replay private: %d", w.Code)
	}

	// When the room empties, reclamation resets visibility back to public and restores default server room name.
	if w := request(t, h, "POST", "/v1/rooms/"+alloc.RoomID+"/heartbeat", Heartbeat{CurrentPlayers: 0, State: "WaitingForPlayers"}, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("empty heartbeat failed: %d", w.Code)
	}
	if w := request(t, h, "GET", "/v1/rooms/code/PUB234", nil, ""); w.Code != 404 {
		t.Fatalf("expected 404 for empty reclaimed room, got %d", w.Code)
	}
	// Re-populating as default public room should now be public again.
	if w := request(t, h, "POST", "/v1/rooms/"+alloc.RoomID+"/heartbeat", Heartbeat{CurrentPlayers: 1, State: "WaitingForPlayers"}, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("reused heartbeat failed: %d", w.Code)
	}
	listAfter := request(t, h, "GET", "/v1/rooms", nil, "")
	_ = json.Unmarshal(listAfter.Body.Bytes(), &listed)
	if len(listed.Rooms) != 1 || listed.Rooms[0].Visibility != "public" || listed.Rooms[0].RoomName != "Default Server" {
		t.Fatalf("expected reclaimed room to reset to public default name, got %+v", listed.Rooms)
	}
}

func TestVisibilityResolve_EnforcesRateLimitAndInvalidCodeContracts(t *testing.T) {
	now := time.Date(2026, 12, 15, 13, 0, 0, 0, time.UTC)
	var mu sync.Mutex
	clock := func() time.Time { mu.Lock(); defer mu.Unlock(); return now }
	reg := New("mgmt-secret", clock, 15*time.Second, 2*time.Second)
	h := reg.Handler()

	// Invalid format rejected before rate limit.
	if w := request(t, h, "GET", "/v1/rooms/code/000000", nil, ""); w.Code != 400 {
		t.Fatalf("expected 400 for invalid code, got %d", w.Code)
	}

	// 30 valid-format probes allowed per minute per IP; 31st returns 429 rate_limited.
	for i := 0; i < 30; i++ {
		w := request(t, h, "GET", "/v1/rooms/code/XYZ234", nil, "")
		if w.Code != 404 {
			t.Fatalf("probe %d expected 404, got %d", i+1, w.Code)
		}
	}
	limited := request(t, h, "GET", "/v1/rooms/code/XYZ234", nil, "")
	if limited.Code != 429 || !strings.Contains(limited.Body.String(), "rate_limited") || limited.Header().Get("Retry-After") == "" {
		t.Fatalf("expected 429 rate_limited with Retry-After, got %d %s", limited.Code, limited.Body.String())
	}

	// Advancing clock past 1 minute resets the window.
	mu.Lock()
	now = now.Add(61 * time.Second)
	mu.Unlock()
	if w := request(t, h, "GET", "/v1/rooms/code/XYZ234", nil, ""); w.Code != 404 {
		t.Fatalf("expected 404 after window reset, got %d", w.Code)
	}
}

func TestRoomName_UnicodeScalarsAndPrintableValidation(t *testing.T) {
	vietnamese := strings.Repeat("\u1ec7", 32)
	emoji := strings.Repeat("\U0001f600", 32)
	for _, name := range []string{vietnamese, emoji, "Ph\u00f2ng c\u1ee7a b\u1ea1n"} {
		if !validCustomRoomName(name) {
			t.Fatal("Rejected valid Unicode room name")
		}
		room := fixture(0)
		room.RoomName = name
		if !validRoom(room.Room) {
			t.Fatal("Registration/heartbeat room rejected accepted name")
		}
	}
	for _, name := range []string{"", vietnamese + "x", emoji + "x", "bad\nname", "bad\tname", "bad\u2028name", string([]byte{0xff})} {
		if validCustomRoomName(name) {
			t.Fatal("Accepted invalid room name")
		}
	}
}
func TestPrivateTicket_CodeProbesShareBoundedResolveRateLimit(t *testing.T) {
	reg := New("mgmt-secret", time.Now, time.Minute, time.Second, stubVisibilityAuth{users: map[string]identity.User{
		"joiner-token": {ID: "u-joiner", Username: "joiner", DisplayName: "Joiner", AuthSessionID: "s-joiner"},
	}})
	h := reg.Handler()
	room := fixture(1)
	room.Visibility = "private"
	if w := request(t, h, "POST", "/v1/rooms/register", room, "mgmt-secret"); w.Code != 200 {
		t.Fatalf("register: %d", w.Code)
	}
	for i := 0; i < 30; i++ {
		w := request(t, h, "POST", "/v1/rooms/"+room.RoomID+"/tickets", map[string]any{"protocolVersion": 5, "roomCode": "BAD234"}, "joiner-token")
		if w.Code != 403 {
			t.Fatalf("probe %d: %d", i, w.Code)
		}
	}
	w := request(t, h, "POST", "/v1/rooms/"+room.RoomID+"/tickets", map[string]any{"protocolVersion": 5, "roomCode": "BAD234"}, "joiner-token")
	if w.Code != 429 || w.Header().Get("Retry-After") == "" {
		t.Fatalf("unlimited private probes: %d", w.Code)
	}
}
