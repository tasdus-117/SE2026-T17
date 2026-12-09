package directory

import (
	"bytes"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
	"time"
)

func fixture(players int) Registration {
	return Registration{Room: Room{RoomID: "0123456789abcdef0123456789abcdef", RoomCode: "ABC234", RoomName: "Arena", Host: "127.0.0.1", Port: 7777, CurrentPlayers: players, MaxPlayers: 4, State: "WaitingForPlayers", ProtocolVersion: 5}}
}
func request(t *testing.T, h http.Handler, method, path string, body any, token string) *httptest.ResponseRecorder {
	t.Helper()
	data, _ := json.Marshal(body)
	r := httptest.NewRequest(method, path, bytes.NewReader(data))
	r.Header.Set("Authorization", "Bearer "+token)
	w := httptest.NewRecorder()
	h.ServeHTTP(w, r)
	return w
}
func TestRegistrationLookupAuthAndPrivacy(t *testing.T) {
	s := New("secret", nil, 0, 0)
	h := s.Handler()
	room := fixture(1)
	room.OwnerKeyVerifier = strings.Repeat("a", 64)
	if w := request(t, h, "POST", "/v1/rooms/register", room, ""); w.Code != 401 {
		t.Fatal(w.Code)
	}
	if w := request(t, h, "POST", "/v1/rooms/register", room, "wrong"); w.Code != 401 {
		t.Fatal(w.Code)
	}
	if w := request(t, h, "POST", "/v1/rooms/register", room, "secret"); w.Code != 200 {
		t.Fatal(w.Code, w.Body)
	}
	for _, path := range []string{"/healthz", "/v1/rooms", "/v1/rooms/code/abc234"} {
		w := request(t, h, "GET", path, nil, "")
		if w.Code != 200 {
			t.Fatal(path, w.Code)
		}
		if strings.Contains(w.Body.String(), "ownerKey") || strings.Contains(w.Body.String(), "secret") {
			t.Fatal("public response leaked protected fields")
		}
	}
	if w := request(t, h, "GET", "/v1/rooms/code/OOOOOO", nil, ""); w.Code != 400 {
		t.Fatal(w.Code)
	}
	if w := request(t, h, "POST", "/v1/rooms/register", Registration{Room: Room{RoomID: "bad"}}, "secret"); w.Code != 400 {
		t.Fatal(w.Code)
	}
	room.ProtocolVersion = 4
	if w := request(t, h, "POST", "/v1/rooms/register", room, "secret"); w.Code != 409 {
		t.Fatal(w.Code)
	}
	if w := request(t, h, "DELETE", "/v1/rooms/"+room.RoomID, nil, "secret"); w.Code != 204 {
		t.Fatal(w.Code)
	}
	if w := request(t, h, "GET", "/v1/rooms/code/ABC234", nil, ""); w.Code != 404 {
		t.Fatal(w.Code)
	}
}
func TestHeartbeatTTLAndDeterministicListing(t *testing.T) {
	var clockMu sync.RWMutex
	now := time.Unix(1000, 0)
	s := New("", func() time.Time { clockMu.RLock(); defer clockMu.RUnlock(); return now }, 15*time.Second, 0)
	h := s.Handler()
	a := fixture(1)
	b := fixture(2)
	b.RoomID = "1123456789abcdef0123456789abcdef"
	b.RoomCode = "ZZZ999"
	request(t, h, "POST", "/v1/rooms/register", b, "")
	request(t, h, "POST", "/v1/rooms/register", a, "")
	w := request(t, h, "GET", "/v1/rooms", nil, "")
	if strings.Index(w.Body.String(), "ABC234") > strings.Index(w.Body.String(), "ZZZ999") {
		t.Fatal("not sorted")
	}
	clockMu.Lock()
	now = now.Add(14 * time.Second)
	clockMu.Unlock()
	if w = request(t, h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{CurrentPlayers: 1, State: "InProgress"}, ""); w.Code != 200 {
		t.Fatal(w.Code)
	}
	clockMu.Lock()
	now = now.Add(time.Second)
	clockMu.Unlock()
	if w = request(t, h, "GET", "/v1/rooms/code/ZZZ999", nil, ""); w.Code != 404 {
		t.Fatal("TTL boundary", w.Code)
	}
	if w = request(t, h, "GET", "/v1/rooms/code/ABC234", nil, ""); w.Code != 409 {
		t.Fatal(w.Code)
	}
	clockMu.Lock()
	now = now.Add(14 * time.Second)
	clockMu.Unlock()
	if w = request(t, h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers"}, ""); w.Code != 404 {
		t.Fatal("evicted server must re-register", w.Code)
	}
	if w = request(t, h, "POST", "/v1/rooms/register", a, ""); w.Code != 200 {
		t.Fatal(w.Code)
	}
}
func TestManagementAuthAndInvalidPayloads(t *testing.T) {
	s := New("secret", nil, 0, 0, testUsers{})
	h := s.Handler()
	room := fixture(1)
	request(t, h, "POST", "/v1/rooms/register", room, "secret")
	for _, path := range []string{"/v1/rooms/" + room.RoomID + "/heartbeat", "/v1/rooms/" + room.RoomID + "/allocation-ack"} {
		if w := request(t, h, "POST", path, nil, ""); w.Code != 401 {
			t.Fatal(path, w.Code)
		}
	}
	if w := request(t, h, "DELETE", "/v1/rooms/"+room.RoomID, nil, "wrong"); w.Code != 401 {
		t.Fatal(w.Code)
	}
	if w := request(t, h, "POST", "/v1/rooms/allocate", map[string]int{"protocolVersion": 4}, "user"); w.Code != 409 {
		t.Fatal(w.Code)
	}
	room.RoomID = "1123456789abcdef0123456789abcdef"
	if w := request(t, h, "POST", "/v1/rooms/register", room, "secret"); w.Code != 409 {
		t.Fatal("duplicate code", w.Code)
	}
	room.RoomCode = "ZZZ999"
	room.CurrentPlayers = 5
	if w := request(t, h, "POST", "/v1/rooms/register", room, "secret"); w.Code != 400 {
		t.Fatal("capacity", w.Code)
	}
	for _, body := range []string{`{`, `{"unknown":true}`, strings.Repeat(" ", 8193) + `{}`} {
		r := httptest.NewRequest("POST", "/v1/rooms/register", strings.NewReader(body))
		r.Header.Set("Authorization", "Bearer secret")
		w := httptest.NewRecorder()
		h.ServeHTTP(w, r)
		if w.Code != 400 {
			t.Fatal("invalid JSON accepted", w.Code)
		}
	}
}
func TestConcurrentAllocationsOnlyOneWinsAndRequiresAck(t *testing.T) {
	s := New("secret", nil, 0, 2*time.Second, testUsers{})
	server := httptest.NewServer(s.Handler())
	defer server.Close()
	room := fixture(0)
	request(t, s.Handler(), "POST", "/v1/rooms/register", room, "secret")
	var wg sync.WaitGroup
	statuses := make(chan int, 40)
	allocations := make(chan Allocation, 40)
	for i := 0; i < 40; i++ {
		wg.Add(1)
		go func(i int) {
			defer wg.Done()
			req, _ := http.NewRequest("POST", server.URL+"/v1/rooms/allocate", strings.NewReader(`{"protocolVersion":5}`))
			req.Header.Set("Authorization", fmt.Sprintf("Bearer user-%d", i))
			resp, e := http.DefaultClient.Do(req)
			if e != nil {
				statuses <- 0
				return
			}
			defer resp.Body.Close()
			statuses <- resp.StatusCode
			if resp.StatusCode == 200 {
				var a Allocation
				_ = json.NewDecoder(resp.Body).Decode(&a)
				allocations <- a
			}
		}(i)
	}
	var assignment Assignment
	deadline := time.Now().Add(time.Second)
	for time.Now().Before(deadline) {
		w := request(t, s.Handler(), "POST", "/v1/rooms/"+room.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers"}, "secret")
		_ = json.Unmarshal(w.Body.Bytes(), &assignment)
		if assignment.Allocated {
			break
		}
		time.Sleep(time.Millisecond)
	}
	if !assignment.Allocated || len(assignment.OwnerKeyVerifier) != 64 {
		t.Fatal("assignment missing")
	}
	if len(allocations) != 0 {
		t.Fatal("credential returned before ACK")
	}
	if w := request(t, s.Handler(), "POST", "/v1/rooms/"+room.RoomID+"/allocation-ack", map[string]string{"ownerKeyVerifier": "wrong"}, "secret"); w.Code != 409 {
		t.Fatal(w.Code)
	}
	if w := request(t, s.Handler(), "POST", "/v1/rooms/"+room.RoomID+"/allocation-ack", map[string]string{"ownerKeyVerifier": assignment.OwnerKeyVerifier}, "secret"); w.Code != 200 {
		t.Fatal(w.Code)
	}
	wg.Wait()
	close(statuses)
	winners := 0
	for code := range statuses {
		if code == 200 {
			winners++
		} else if code != 503 {
			t.Fatal(code)
		}
	}
	if winners != 1 {
		t.Fatal("allocation winners", winners)
	}
	a := <-allocations
	if len(a.OwnerKey) != 43 || a.ExpiresInSeconds <= 0 {
		t.Fatal("invalid allocation")
	}
	hash := sha256.Sum256([]byte(a.OwnerKey))
	if hex.EncodeToString(hash[:]) != assignment.OwnerKeyVerifier {
		t.Fatal("verifier mismatch")
	}
	if w := request(t, s.Handler(), "GET", "/v1/rooms/code/ABC234", nil, ""); w.Code != 404 {
		t.Fatal("unclaimed allocation must stay private")
	}
	request(t, s.Handler(), "POST", "/v1/rooms/"+room.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers", CurrentPlayers: 1}, "secret")
	if w := request(t, s.Handler(), "GET", "/v1/rooms/code/ABC234", nil, ""); w.Code != 200 {
		t.Fatal(w.Code)
	}
}
func TestLeaseTimeoutAndRetryDoNotAllocateTwice(t *testing.T) {
	var mu sync.Mutex
	now := time.Unix(100, 0)
	s := New("", func() time.Time { mu.Lock(); defer mu.Unlock(); return now }, time.Hour, time.Millisecond, testUsers{})
	h := s.Handler()
	room := fixture(0)
	request(t, h, "POST", "/v1/rooms/register", room, "")
	if w := request(t, h, "POST", "/v1/rooms/allocate", map[string]int{"protocolVersion": 5}, "user"); w.Code != 503 {
		t.Fatal(w.Code)
	}
	if w := request(t, h, "POST", "/v1/rooms/allocate", nil, "user"); w.Code != 409 {
		t.Fatal("lease must remain reserved", w.Code)
	}
	mu.Lock()
	now = now.Add(30 * time.Second)
	mu.Unlock()
	s.Sweep()
	s.mu.RLock()
	leased := s.rooms[room.RoomID].lease != nil
	s.mu.RUnlock()
	if leased {
		t.Fatal("expired lease retained")
	}
}
func TestCleanShutdownAndEvictionWorkerCancellation(t *testing.T) {
	listener, e := net.Listen("tcp", "127.0.0.1:0")
	if e != nil {
		t.Fatal(e)
	}
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan error, 1)
	go func() { done <- Serve(ctx, listener, New("", nil, 0, 0)) }()
	resp, e := http.Get("http://" + listener.Addr().String() + "/healthz")
	if e != nil {
		t.Fatal(e)
	}
	_, _ = io.Copy(io.Discard, resp.Body)
	resp.Body.Close()
	cancel()
	select {
	case e = <-done:
		if e != nil {
			t.Fatal(e)
		}
	case <-time.After(4 * time.Second):
		t.Fatal("shutdown hung")
	}
	if c, e := net.DialTimeout("tcp", listener.Addr().String(), time.Second); e == nil {
		c.Close()
		t.Fatal("listener leaked")
	}
}
