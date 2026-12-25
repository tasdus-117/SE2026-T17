package main

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

func TestPoolRoomHeartbeatPendingFollowsAssignment(t *testing.T) {
	var mu sync.Mutex
	calls := map[string]int{}
	var badHeartbeat bool
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		var body struct {
			CurrentPlayers int    `json:"currentPlayers"`
			State          string `json:"state"`
			OwnerPending   bool   `json:"ownerPending"`
		}
		if json.NewDecoder(r.Body).Decode(&body) != nil {
			w.WriteHeader(400)
			return
		}
		mu.Lock()
		defer mu.Unlock()
		call := calls[r.URL.Path]
		calls[r.URL.Path]++
		// First two polls see no lease; the third sees an assignment. Every
		// subsequent heartbeat must retain pending, even after ACK observation.
		if r.Method != "POST" || body.CurrentPlayers != 0 || body.State != "WaitingForPlayers" || body.OwnerPending != (call >= 3) {
			badHeartbeat = true
		}
		_ = json.NewEncoder(w).Encode(map[string]any{"allocated": call == 2})
	}))
	defer server.Close()
	d := driver{ctx: context.Background(), client: server.Client(), base: server.URL}
	poller := poolRoomPoller{}
	for i := 0; i < 3; i++ {
		poller.heartbeat(&d, "/v1/rooms/a")
	}
	// One room's pending state must not make another empty pool room ineligible.
	poller.heartbeat(&d, "/v1/rooms/b")
	for i := 0; i < 3; i++ {
		poller.heartbeat(&d, "/v1/rooms/a")
	}
	mu.Lock()
	defer mu.Unlock()
	if badHeartbeat || d.unexpected != 0 || !poller.pending["/v1/rooms/a"] || poller.pending["/v1/rooms/b"] {
		t.Fatal("pool heartbeat made an unassigned room pending or dropped assigned-room pending state")
	}
}

func TestConcurrentAccessTokenRefreshRotatesOncePerDeadline(t *testing.T) {
	var seconds atomic.Int64
	base := time.Unix(0, 0)
	var mu sync.Mutex
	refreshCalls := 0
	duplicateRefresh := false
	refresh := "fixture-refresh-0"
	issued := map[string]bool{"fixture-access-0": true}
	var active, peak atomic.Int64
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/v1/auth/refresh":
			current := active.Add(1)
			defer active.Add(-1)
			for old := peak.Load(); current > old && !peak.CompareAndSwap(old, current); old = peak.Load() {
			}
			var body struct {
				RefreshToken string `json:"refreshToken"`
			}
			if r.Method != "POST" || json.NewDecoder(r.Body).Decode(&body) != nil {
				w.WriteHeader(400)
				return
			}
			mu.Lock()
			refreshCalls++
			if body.RefreshToken != refresh {
				duplicateRefresh = true
				mu.Unlock()
				w.WriteHeader(401)
				return
			}
			access := fmt.Sprintf("fixture-access-%d", refreshCalls)
			refresh = fmt.Sprintf("fixture-refresh-%d", refreshCalls)
			nextRefresh := refresh
			issued[access] = true
			mu.Unlock()
			// Keep rotation in flight while the other readers reach the mutex.
			time.Sleep(5 * time.Millisecond)
			_ = json.NewEncoder(w).Encode(map[string]any{"accessToken": access, "refreshToken": nextRefresh, "expiresInSeconds": 900})
		case "/v1/auth/me":
			mu.Lock()
			valid := issued[strings.TrimPrefix(r.Header.Get("Authorization"), "Bearer ")]
			mu.Unlock()
			if !valid {
				w.WriteHeader(401)
				return
			}
			_ = json.NewEncoder(w).Encode(map[string]string{"userId": "fixture-user"})
		default:
			w.WriteHeader(404)
		}
	}))
	defer server.Close()
	d := driver{ctx: context.Background(), client: server.Client(), base: server.URL}
	source := newRotatingAccessToken(authCredentials{"fixture-access-0", "fixture-refresh-0", 900 * time.Second},
		func() time.Time { return base.Add(time.Duration(seconds.Load()) * time.Second) }, d.refreshCredentials)
	var readerErrors atomic.Int64
	readBatch := func(want string) {
		parallel(48, func(int) {
			token, err := source.accessToken()
			if err != nil || token != want {
				readerErrors.Add(1)
				return
			}
			d.request("auth-me", "GET", "/v1/auth/me", token, nil, 200)
		})
	}
	seconds.Store(599)
	readBatch("fixture-access-0")
	for cycle := 1; cycle <= 3; cycle++ {
		seconds.Store(int64(cycle * 600))
		readBatch(fmt.Sprintf("fixture-access-%d", cycle))
	}
	mu.Lock()
	defer mu.Unlock()
	if refreshCalls != 3 || duplicateRefresh || peak.Load() != 1 || readerErrors.Load() != 0 || d.unexpected != 0 {
		t.Fatal("rotation did not serialize, used stale credentials, or duplicated a refresh")
	}
	if aggregate(d.samples, 1)["auth-refresh"].TwoXX != 3 {
		t.Fatal("refresh requests missing from endpoint metrics")
	}
	// Exercise the same writers as live runs: neither raw request metrics nor
	// JSON/Markdown reports may contain access or refresh credentials.
	raw, err := json.Marshal(d.samples)
	if err != nil {
		t.Fatal(err)
	}
	out := t.TempDir()
	r := healthyReport()
	r.Endpoints = aggregate(d.samples, 1)
	if err := writeReport(out, r); err != nil {
		t.Fatal(err)
	}
	for _, name := range []string{"directory.json", "directory.md"} {
		data, err := os.ReadFile(filepath.Join(out, name))
		if err != nil {
			t.Fatal(err)
		}
		raw = append(raw, data...)
	}
	if strings.Contains(string(raw), "fixture-access-") || strings.Contains(string(raw), "fixture-refresh-") {
		t.Fatal("credential leaked into report or request metrics")
	}
}

func TestAccessTokenRefreshFailureIsLatchedAndRedacted(t *testing.T) {
	now := time.Unix(0, 0)
	var calls atomic.Int64
	source := newRotatingAccessToken(authCredentials{"fixture-access", "fixture-refresh", 900 * time.Second},
		func() time.Time { return now }, func(string) (authCredentials, error) {
			calls.Add(1)
			return authCredentials{}, errors.New("uncertain response for fixture-refresh")
		})
	now = now.Add(600 * time.Second)
	var badResult atomic.Bool
	parallel(48, func(int) {
		token, err := source.accessToken()
		if token != "" || err == nil || strings.Contains(err.Error(), "fixture-refresh") {
			badResult.Store(true)
		}
	})
	if calls.Load() != 1 || badResult.Load() {
		t.Fatal("ambiguous refresh was retried or its error exposed credentials")
	}
}

func TestAccessTokenRefreshRespectsShorterTTL(t *testing.T) {
	now := time.Unix(0, 0)
	calls := 0
	source := newRotatingAccessToken(authCredentials{"fixture-access-0", "fixture-refresh-0", 30 * time.Second},
		func() time.Time { return now }, func(string) (authCredentials, error) {
			calls++
			return authCredentials{"fixture-access-1", "fixture-refresh-1", 30 * time.Second}, nil
		})
	now = now.Add(19 * time.Second)
	if _, err := source.accessToken(); err != nil || calls != 0 {
		t.Fatal("refreshed before the safe deadline")
	}
	now = now.Add(time.Second)
	if _, err := source.accessToken(); err != nil || calls != 1 {
		t.Fatal("did not refresh before the shorter server TTL")
	}
}
