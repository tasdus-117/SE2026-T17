package main

import (
	"context"
	"encoding/json"
	"io"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"smallarena/room-directory/internal/auth"
	"smallarena/room-directory/internal/directory"
	"smallarena/room-directory/internal/httpapi"
)

func TestM54EUnsafeBindFailsBeforeOpeningDatabase(t *testing.T) {
	path := filepath.Join(t.TempDir(), "private", "auth.db")
	t.Setenv("AUTH_DB_PATH", path)
	t.Setenv("ROOM_DIRECTORY_TRUSTED_PROXIES", "")
	t.Setenv("ROOM_DIRECTORY_AUTH_TOKEN", "")
	if run("0.0.0.0:0") == nil {
		t.Fatal("unsafe bind accepted")
	}
	if _, err := os.Stat(path); !os.IsNotExist(err) {
		t.Fatal("database touched before transport validation", err)
	}
}

func TestCombinedRoutesAndGracefulShutdown(t *testing.T) {
	c := auth.DefaultConfig()
	c.Memory = 8192
	c.Time = 1
	c.Threads = 1
	store, err := auth.OpenStore(context.Background(), filepath.Join(t.TempDir(), "private", "auth.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer store.Close()
	service, err := auth.NewService(store, c)
	if err != nil {
		t.Fatal(err)
	}
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	done := make(chan error, 1)
	transport, err := httpapi.LoadConfig(l.Addr().String(), func(key string) string {
		if key == "ROOM_DIRECTORY_AUTH_TOKEN" {
			return "management-only"
		}
		return ""
	})
	if err != nil {
		t.Fatal(err)
	}
	go func() { done <- serve(ctx, l, directory.New("management-only", nil, 0, 0), service, transport) }()
	client := http.Client{Timeout: time.Second}
	root := "http://" + l.Addr().String()
	for path, want := range map[string]int{"/healthz": 200, "/v1/rooms": 200, "/v1/auth/me": 401} {
		r, err := client.Get(root + path)
		if err != nil {
			t.Fatal(err)
		}
		io.Copy(io.Discard, r.Body)
		r.Body.Close()
		if r.StatusCode != want {
			t.Fatal(path, r.StatusCode)
		}
		if r.Header.Get("X-Content-Type-Options") != "nosniff" || r.Header.Get("Cache-Control") != "no-store" {
			t.Fatal("security headers missing")
		}
	}
	r, err := client.Post(root+"/v1/rooms/register", "application/json", strings.NewReader(`{}`))
	if err != nil {
		t.Fatal(err)
	}
	r.Body.Close()
	if r.StatusCode != 401 {
		t.Fatal("directory protection changed")
	}
	r, err = client.Post(root+"/v1/auth/register", "application/json", strings.NewReader(`{"username":"NewPlayer","displayName":"Player","password":"the maple forest has twelve moons"}`))
	if err != nil {
		t.Fatal(err)
	}
	r.Body.Close()
	if r.StatusCode != 201 {
		t.Fatal(r.StatusCode)
	}
	post := func(path, body, token string) *http.Response {
		t.Helper()
		req, err := http.NewRequest("POST", root+path, strings.NewReader(body))
		if err != nil {
			t.Fatal(err)
		}
		if token != "" {
			req.Header.Set("Authorization", "Bearer "+token)
		}
		res, err := client.Do(req)
		if err != nil {
			t.Fatal(err)
		}
		return res
	}
	r = post("/v1/auth/login", `{"username":"NewPlayer","password":"the maple forest has twelve moons"}`, "")
	var tokens auth.Tokens
	if err := json.NewDecoder(r.Body).Decode(&tokens); err != nil || r.StatusCode != 200 {
		t.Fatal("login", r.StatusCode, err)
	}
	r.Body.Close()
	id := strings.Repeat("a", 32)
	r = post("/v1/rooms/register", `{"roomId":"`+id+`","roomCode":"ABC234","roomName":"Online","host":"127.0.0.1","port":7777,"currentPlayers":0,"maxPlayers":4,"state":"WaitingForPlayers","protocolVersion":5}`, "management-only")
	r.Body.Close()
	if r.StatusCode != 200 {
		t.Fatal("registration", r.StatusCode)
	}
	r = post("/v1/rooms/allocate", `{"protocolVersion":5}`, "")
	r.Body.Close()
	if r.StatusCode != 401 {
		t.Fatal("unauthenticated allocation")
	}
	allocated := make(chan *http.Response, 1)
	allocationError := make(chan error, 1)
	go func() {
		req, _ := http.NewRequest("POST", root+"/v1/rooms/allocate", strings.NewReader(`{"protocolVersion":5}`))
		req.Header.Set("Authorization", "Bearer "+tokens.AccessToken)
		res, err := client.Do(req)
		if err != nil {
			allocationError <- err
			return
		}
		allocated <- res
	}()
	var assignment directory.Assignment
	deadline := time.Now().Add(time.Second)
	for time.Now().Before(deadline) {
		r = post("/v1/rooms/"+id+"/heartbeat", `{"currentPlayers":0,"state":"WaitingForPlayers","ownerPending":false}`, "management-only")
		err := json.NewDecoder(r.Body).Decode(&assignment)
		r.Body.Close()
		if err != nil {
			t.Fatal(err)
		}
		if assignment.Allocated {
			break
		}
		time.Sleep(time.Millisecond)
	}
	if !assignment.Allocated {
		t.Fatal("no pending allocation")
	}
	body, _ := json.Marshal(map[string]string{"ownerKeyVerifier": assignment.OwnerKeyVerifier})
	r = post("/v1/rooms/"+id+"/allocation-ack", string(body), "management-only")
	r.Body.Close()
	if r.StatusCode != 200 {
		t.Fatal("ACK", r.StatusCode)
	}
	select {
	case r = <-allocated:
	case err := <-allocationError:
		t.Fatal(err)
	case <-time.After(2 * time.Second):
		t.Fatal("allocation timeout")
	}
	var allocation directory.Allocation
	err = json.NewDecoder(r.Body).Decode(&allocation)
	r.Body.Close()
	if err != nil || r.StatusCode != 200 {
		t.Fatal("allocation", r.StatusCode, err)
	}
	body, _ = json.Marshal(map[string]any{"ticket": allocation.AdmissionTicket, "roomId": id, "allocationGeneration": allocation.AllocationGeneration, "protocolVersion": 5})
	r = post("/v1/internal/tickets/consume", string(body), "management-only")
	var claims directory.Principal
	err = json.NewDecoder(r.Body).Decode(&claims)
	r.Body.Close()
	if err != nil || r.StatusCode != 200 || claims.UserID != tokens.User.ID || claims.AuthSessionID == "" {
		t.Fatal("unverified identity", r.StatusCode, err)
	}
	r = post("/v1/auth/logout", "", tokens.AccessToken)
	r.Body.Close()
	if r.StatusCode != 204 {
		t.Fatal("logout", r.StatusCode)
	}
	for _, path := range []string{"/v1/rooms/allocate", "/v1/rooms/" + id + "/tickets"} {
		r = post(path, `{"protocolVersion":5}`, tokens.AccessToken)
		r.Body.Close()
		if r.StatusCode != 401 {
			t.Fatal("revoked access accepted", path, r.StatusCode)
		}
	}
	cancel()
	select {
	case err := <-done:
		if err != nil {
			t.Fatal(err)
		}
	case <-time.After(5 * time.Second):
		t.Fatal("HTTP/reaper/cleanup did not stop")
	}
}
