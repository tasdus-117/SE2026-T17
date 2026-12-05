package directory

import (
	"context"
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"errors"
	"io"
	"net"
	"net/http"
	"sort"
	"strings"
	"sync"
	"time"
)

const alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"

type Room struct {
	RoomID          string `json:"roomId"`
	RoomCode        string `json:"roomCode"`
	RoomName        string `json:"roomName"`
	Host            string `json:"host"`
	Port            int    `json:"port"`
	CurrentPlayers  int    `json:"currentPlayers"`
	MaxPlayers      int    `json:"maxPlayers"`
	State           string `json:"state"`
	ProtocolVersion int    `json:"protocolVersion"`
}
type Registration struct {
	Room
	OwnerKeyVerifier string `json:"ownerKeyVerifier,omitempty"`
	OwnerPending     bool   `json:"ownerPending"`
}
type Heartbeat struct {
	CurrentPlayers int    `json:"currentPlayers"`
	State          string `json:"state"`
	OwnerPending   bool   `json:"ownerPending"`
}
type Assignment struct {
	Allocated         bool   `json:"allocated"`
	OwnerKeyVerifier  string `json:"ownerKeyVerifier,omitempty"`
	LeaseExpiresAtUTC int64  `json:"leaseExpiresAtUtc,omitempty"`
}
type Allocation struct {
	Room
	OwnerKey         string `json:"ownerKey"`
	ExpiresInSeconds int    `json:"expiresInSeconds"`
}
type lease struct {
	key, verifier  string
	expires        time.Time
	acked, claimed bool
	done           chan struct{}
}
type record struct {
	room         Room
	seen         time.Time
	ownerPending bool
	lease        *lease
}
type Registry struct {
	mu           sync.RWMutex
	rooms        map[string]*record
	now          func() time.Time
	ttl, ackWait time.Duration
	tokenHash    [32]byte
	auth         bool
}

func New(token string, now func() time.Time, ttl, ackWait time.Duration) *Registry {
	if now == nil {
		now = time.Now
	}
	if ttl <= 0 {
		ttl = 15 * time.Second
	}
	if ackWait <= 0 {
		ackWait = 8 * time.Second
	}
	return &Registry{rooms: make(map[string]*record), now: now, ttl: ttl, ackWait: ackWait, tokenHash: sha256.Sum256([]byte(token)), auth: token != ""}
}
func validCode(code string) bool {
	if len(code) != 6 {
		return false
	}
	for _, c := range code {
		if !strings.ContainsRune(alphabet, c) {
			return false
		}
	}
	return true
}
func validID(id string) bool      { b, e := hex.DecodeString(id); return e == nil && len(b) == 16 }
func validVerifier(v string) bool { b, e := hex.DecodeString(v); return e == nil && len(b) == 32 }
func validState(s string) bool {
	return s == "Starting" || s == "WaitingForPlayers" || s == "Countdown" || s == "InProgress" || s == "Ended" || s == "Draining"
}
func validRoom(r Room) bool {
	return validID(r.RoomID) && validCode(r.RoomCode) && len(r.RoomName) > 0 && len(r.RoomName) <= 64 && !strings.ContainsAny(r.RoomName, "\r\n\x00") && len(r.Host) > 0 && len(r.Host) <= 253 && !strings.ContainsAny(r.Host, "/:?#@ \r\n") && r.Port > 0 && r.Port <= 65535 && r.MaxPlayers == 4 && r.CurrentPlayers >= 0 && r.CurrentPlayers <= 4 && validState(r.State)
}
func (s *Registry) pruneLocked() {
	now := s.now()
	for id, r := range s.rooms {
		if now.Sub(r.seen) >= s.ttl {
			delete(s.rooms, id)
			continue
		}
		if r.lease != nil && !now.Before(r.lease.expires) {
			r.lease = nil
		}
	}
}
func (s *Registry) Sweep() { s.mu.Lock(); defer s.mu.Unlock(); s.pruneLocked() }
func (s *Registry) Run(ctx context.Context, interval time.Duration) {
	if interval <= 0 {
		interval = 2 * time.Second
	}
	ticker := time.NewTicker(interval)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
			s.Sweep()
		}
	}
}
func write(w http.ResponseWriter, status int, value any) {
	w.Header().Set("Content-Type", "application/json")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(value)
}
func fail(w http.ResponseWriter, status int, code string) {
	write(w, status, map[string]string{"code": code})
}
func decode(w http.ResponseWriter, r *http.Request, v any) bool {
	r.Body = http.MaxBytesReader(w, r.Body, 8192)
	defer r.Body.Close()
	d := json.NewDecoder(r.Body)
	d.DisallowUnknownFields()
	if d.Decode(v) != nil || d.Decode(new(any)) != io.EOF {
		fail(w, 400, "invalid_request")
		return false
	}
	return true
}
func (s *Registry) protected(next http.HandlerFunc) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		if s.auth {
			header := r.Header.Get("Authorization")
			hash := sha256.Sum256([]byte(strings.TrimPrefix(header, "Bearer ")))
			if !strings.HasPrefix(header, "Bearer ") || subtle.ConstantTimeCompare(hash[:], s.tokenHash[:]) != 1 {
				fail(w, 401, "unauthorized")
				return
			}
		}
		next(w, r)
	}
}
func (s *Registry) Handler() http.Handler {
	m := http.NewServeMux()
	m.HandleFunc("GET /healthz", func(w http.ResponseWriter, r *http.Request) { write(w, 200, map[string]string{"status": "ok"}) })
	m.HandleFunc("POST /v1/rooms/register", s.protected(s.register))
	m.HandleFunc("POST /v1/rooms/{roomId}/heartbeat", s.protected(s.heartbeat))
	m.HandleFunc("POST /v1/rooms/{roomId}/allocation-ack", s.protected(s.ack))
	m.HandleFunc("DELETE /v1/rooms/{roomId}", s.protected(s.remove))
	m.HandleFunc("GET /v1/rooms", s.list)
	m.HandleFunc("GET /v1/rooms/code/{roomCode}", s.resolve)
	m.HandleFunc("POST /v1/rooms/allocate", s.allocate)
	return m
}
func (s *Registry) register(w http.ResponseWriter, r *http.Request) {
	var body Registration
	if !decode(w, r, &body) {
		return
	}
	if body.ProtocolVersion == 0 {
		body.ProtocolVersion = 5
	}
	if body.ProtocolVersion != 5 {
		fail(w, 409, "protocol_mismatch")
		return
	}
	if !validRoom(body.Room) || body.OwnerKeyVerifier != "" && !validVerifier(body.OwnerKeyVerifier) {
		fail(w, 400, "invalid_request")
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.pruneLocked()
	for id, old := range s.rooms {
		if id != body.RoomID && old.room.RoomCode == body.RoomCode {
			fail(w, 409, "room_code_in_use")
			return
		}
	}
	if old := s.rooms[body.RoomID]; old != nil {
		if old.room.RoomCode != body.RoomCode || old.room.Host != body.Host || old.room.Port != body.Port {
			fail(w, 409, "room_identity_mismatch")
			return
		}
		old.room = body.Room
		old.seen = s.now()
		old.ownerPending = body.OwnerPending
	} else {
		if len(s.rooms) >= 256 {
			fail(w, 503, "registry_full")
			return
		}
		s.rooms[body.RoomID] = &record{room: body.Room, seen: s.now(), ownerPending: body.OwnerPending}
	}
	write(w, 200, map[string]bool{"registered": true})
}
func (s *Registry) heartbeat(w http.ResponseWriter, r *http.Request) {
	var body Heartbeat
	if !decode(w, r, &body) {
		return
	}
	if body.CurrentPlayers < 0 || body.CurrentPlayers > 4 || !validState(body.State) {
		fail(w, 400, "invalid_request")
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.pruneLocked()
	room := s.rooms[r.PathValue("roomId")]
	if room == nil {
		fail(w, 404, "room_not_found")
		return
	}
	room.seen = s.now()
	room.room.CurrentPlayers = body.CurrentPlayers
	room.room.State = body.State
	room.ownerPending = body.OwnerPending
	assignment := Assignment{}
	if l := room.lease; l != nil {
		if l.acked && body.CurrentPlayers > 0 && !body.OwnerPending {
			l.claimed = true
			l.key = ""
		}
		if !l.claimed {
			assignment = Assignment{true, l.verifier, l.expires.UnixMilli()}
		}
	}
	write(w, 200, assignment)
}
func (s *Registry) ack(w http.ResponseWriter, r *http.Request) {
	var body struct {
		OwnerKeyVerifier string `json:"ownerKeyVerifier"`
	}
	if !decode(w, r, &body) {
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.pruneLocked()
	room := s.rooms[r.PathValue("roomId")]
	if room == nil {
		fail(w, 404, "room_not_found")
		return
	}
	if room.lease == nil || subtle.ConstantTimeCompare([]byte(body.OwnerKeyVerifier), []byte(room.lease.verifier)) != 1 {
		fail(w, 409, "allocation_expired")
		return
	}
	if !room.lease.acked {
		room.lease.acked = true
		close(room.lease.done)
	}
	write(w, 200, map[string]bool{"ready": true})
}
func (s *Registry) remove(w http.ResponseWriter, r *http.Request) {
	s.mu.Lock()
	delete(s.rooms, r.PathValue("roomId"))
	s.mu.Unlock()
	w.WriteHeader(204)
}
func visible(r *record) bool {
	return r.room.State == "WaitingForPlayers" && r.room.CurrentPlayers > 0 && r.room.CurrentPlayers < 4 && !r.ownerPending && (r.lease == nil || r.lease.acked)
}
func (s *Registry) list(w http.ResponseWriter, r *http.Request) {
	s.mu.Lock()
	s.pruneLocked()
	rooms := make([]Room, 0)
	for _, v := range s.rooms {
		if visible(v) {
			rooms = append(rooms, v.room)
		}
	}
	s.mu.Unlock()
	sort.Slice(rooms, func(i, j int) bool { return rooms[i].RoomCode < rooms[j].RoomCode })
	if len(rooms) > 64 {
		rooms = rooms[:64]
	}
	write(w, 200, struct {
		Rooms []Room `json:"rooms"`
	}{rooms})
}
func (s *Registry) resolve(w http.ResponseWriter, r *http.Request) {
	code := strings.ToUpper(strings.TrimSpace(r.PathValue("roomCode")))
	if !validCode(code) {
		fail(w, 400, "invalid_code_format")
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.pruneLocked()
	for _, v := range s.rooms {
		if v.room.RoomCode == code {
			if v.room.ProtocolVersion != 5 {
				fail(w, 409, "protocol_mismatch")
				return
			}
			if v.room.State != "WaitingForPlayers" {
				fail(w, 409, "match_already_in_progress")
				return
			}
			if v.room.CurrentPlayers >= 4 {
				fail(w, 409, "room_full")
				return
			}
			if !visible(v) {
				break
			}
			write(w, 200, v.room)
			return
		}
	}
	fail(w, 404, "room_not_found")
}
func (s *Registry) allocate(w http.ResponseWriter, r *http.Request) {
	var body struct {
		ProtocolVersion int `json:"protocolVersion"`
	}
	if !decode(w, r, &body) {
		return
	}
	if body.ProtocolVersion != 0 && body.ProtocolVersion != 5 {
		fail(w, 409, "protocol_mismatch")
		return
	}
	s.mu.Lock()
	s.pruneLocked()
	var chosen *record
	if chosen == nil {
		ids := make([]string, 0, len(s.rooms))
		for id := range s.rooms {
			ids = append(ids, id)
		}
		sort.Strings(ids)
		for _, id := range ids {
			v := s.rooms[id]
			if v.room.State == "WaitingForPlayers" && v.room.CurrentPlayers == 0 && !v.ownerPending && v.lease == nil {
				chosen = v
				break
			}
		}
		if chosen == nil {
			s.mu.Unlock()
			fail(w, 503, "no_available_rooms")
			return
		}
		var entropy [32]byte
		if _, e := rand.Read(entropy[:]); e != nil {
			s.mu.Unlock()
			fail(w, 503, "service_unavailable")
			return
		}
		key := base64.RawURLEncoding.EncodeToString(entropy[:])
		hash := sha256.Sum256([]byte(key))
		chosen.lease = &lease{key: key, verifier: hex.EncodeToString(hash[:]), expires: s.now().Add(60 * time.Second), done: make(chan struct{})}
	}
	l := chosen.lease
	id := chosen.room.RoomID
	s.mu.Unlock()
	timer := time.NewTimer(s.ackWait)
	defer timer.Stop()
	select {
	case <-l.done:
	case <-r.Context().Done():
		return
	case <-timer.C:
		fail(w, 503, "allocation_not_ready")
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.pruneLocked()
	if s.rooms[id] != chosen || chosen.lease != l || !l.acked || l.claimed {
		fail(w, 409, "allocation_expired")
		return
	}
	write(w, 200, Allocation{chosen.room, l.key, int(l.expires.Sub(s.now()).Seconds())})
}

// Serve owns both the HTTP listener and eviction worker, and bounds graceful shutdown.
func Serve(ctx context.Context, listener net.Listener, registry *Registry) error {
	worker, cancel := context.WithCancel(ctx)
	defer cancel()
	done := make(chan struct{})
	go func() { defer close(done); registry.Run(worker, 2*time.Second) }()
	server := &http.Server{Handler: registry.Handler(), ReadHeaderTimeout: 2 * time.Second, ReadTimeout: 5 * time.Second, WriteTimeout: 12 * time.Second, IdleTimeout: 30 * time.Second, MaxHeaderBytes: 8192}
	stopped := make(chan struct{})
	go func() {
		defer close(stopped)
		<-worker.Done()
		stop, c := context.WithTimeout(context.Background(), 3*time.Second)
		defer c()
		if server.Shutdown(stop) != nil {
			_ = server.Close()
		}
	}()
	err := server.Serve(listener)
	cancel()
	<-done
	<-stopped
	if errors.Is(err, http.ErrServerClosed) {
		return nil
	}
	return err
}
