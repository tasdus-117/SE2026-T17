package directory

import (
	"context"
	"crypto/cipher"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/hex"
	"encoding/json"
	"errors"
	"io"
	"net"
	"net/http"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
	"unicode"
	"unicode/utf8"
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
	Visibility      string `json:"visibility,omitempty"`
	ProtocolVersion int    `json:"protocolVersion"`
}
type Registration struct {
	Room
	OwnerKeyVerifier string `json:"ownerKeyVerifier,omitempty"`
	OwnerPending     bool   `json:"ownerPending"`
}
type admissionReceipt struct {
	principal Principal
	attemptID string
}
type AdmissionRelease struct {
	AdmissionAttemptID   string `json:"admissionAttemptId,omitempty"`
	TicketHash           string `json:"ticketHash"`
	AllocationGeneration uint64 `json:"allocationGeneration"`
}
type Heartbeat struct {
	ReleasedAdmissions []AdmissionRelease `json:"releasedAdmissions,omitempty"`
	CurrentPlayers     int                `json:"currentPlayers"`
	State              string             `json:"state"`
	OwnerPending       bool               `json:"ownerPending"`
}
type Assignment struct {
	AllocationGeneration uint64 `json:"allocationGeneration"`
	Allocated            bool   `json:"allocated"`
	OwnerKeyVerifier     string `json:"ownerKeyVerifier,omitempty"`
	LeaseExpiresAtUTC    int64  `json:"leaseExpiresAtUtc,omitempty"`
	Visibility           string `json:"visibility,omitempty"`
	RoomName             string `json:"roomName,omitempty"`
}
type Allocation struct {
	Room
	OwnerKey              string `json:"ownerKey"`
	ExpiresInSeconds      int    `json:"expiresInSeconds"`
	LeaseExpiresInSeconds int    `json:"leaseExpiresInSeconds"`
	AllocationGeneration  uint64 `json:"allocationGeneration"`
	AdmissionTicket       string `json:"admissionTicket"`
}
type lease struct {
	key, verifier  string
	expires        time.Time
	acked, claimed bool
	done           chan struct{}
	owner          Principal
	generation     uint64
	ticketHash     [32]byte
	retryTicket    []byte
}
type resolveBucket struct {
	count   int
	expires time.Time
}
type record struct {
	room              Room
	defaultRoomName   string
	seen              time.Time
	ownerPending      bool
	lease             *lease
	generation        uint64
	users             map[string]Principal
	admissionReceipts map[[32]byte]admissionReceipt
}
type Registry struct {
	mu             sync.RWMutex
	rooms          map[string]*record
	now            func() time.Time
	ttl, ackWait   time.Duration
	tokenHash      [32]byte
	auth           bool
	usersAuth      UserAuthenticator
	tickets        map[[32]byte]*ticket
	quotas         map[string]string
	retries        map[retryKey]retryAllocation
	resolveLimits  map[string]resolveBucket
	nextGeneration uint64
	retryCipher    cipher.AEAD
}

func New(token string, now func() time.Time, ttl, ackWait time.Duration, users ...UserAuthenticator) *Registry {
	if now == nil {
		now = time.Now
	}
	if ttl <= 0 {
		ttl = 15 * time.Second
	}
	if ackWait <= 0 {
		ackWait = 8 * time.Second
	}
	s := &Registry{rooms: make(map[string]*record), now: now, ttl: ttl, ackWait: ackWait, tokenHash: sha256.Sum256([]byte(token)), auth: token != "",
		tickets: make(map[[32]byte]*ticket), quotas: make(map[string]string), retries: make(map[retryKey]retryAllocation), resolveLimits: make(map[string]resolveBucket)}
	if len(users) > 0 {
		s.usersAuth = users[0]
	}
	return s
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
	return s == "Idle" || s == "Starting" || s == "WaitingForPlayers" || s == "Countdown" || s == "InProgress" || s == "Ended" || s == "Draining"
}
func normalizeVisibility(v string) (string, bool) {
	switch strings.ToLower(strings.TrimSpace(v)) {
	case "", "public":
		return "public", true
	case "private":
		return "private", true
	default:
		return "", false
	}
}
func validCustomRoomName(name string) bool {
	return validPrintableRoomName(name, 32)
}
func validPrintableRoomName(name string, limit int) bool {
	if !utf8.ValidString(name) || utf8.RuneCountInString(name) < 1 || utf8.RuneCountInString(name) > limit {
		return false
	}
	for _, c := range name {
		if !unicode.IsPrint(c) {
			return false
		}
	}
	return true
}
func validRoom(r Room) bool {
	_, visOk := normalizeVisibility(r.Visibility)
	return visOk && validID(r.RoomID) && validCode(r.RoomCode) && validPrintableRoomName(r.RoomName, 64) && len(r.Host) > 0 && len(r.Host) <= 253 && !strings.ContainsAny(r.Host, "/:?#@ \r\n") && r.Port > 0 && r.Port <= 65535 && r.MaxPlayers == 4 && r.CurrentPlayers >= 0 && r.CurrentPlayers <= 4 && validState(r.State)
}
func (s *Registry) pruneLocked() {
	now := s.now()
	for id, r := range s.rooms {
		if now.Sub(r.seen) >= s.ttl {
			s.clearRoomLocked(r)
			delete(s.rooms, id)
			continue
		}
		if r.lease != nil && !now.Before(r.lease.expires) {
			if !r.lease.claimed {
				s.clearRoomLocked(r)
			} else {
				r.lease = nil
			}
		}
	}
	for hash, t := range s.tickets {
		if !now.Before(t.expires) {
			delete(s.tickets, hash)
			s.releasePendingQuotaLocked(t)
		}
	}
	for key, r := range s.retries {
		if !now.Before(r.expires) {
			delete(s.retries, key)
		}
	}
	for ip, b := range s.resolveLimits {
		if !now.Before(b.expires) {
			delete(s.resolveLimits, ip)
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
	m.HandleFunc("POST /v1/rooms/{roomId}/tickets", s.issueTicket)
	m.HandleFunc("POST /v1/internal/tickets/consume", s.protected(s.consumeTicket))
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
	body.Room.Visibility, _ = normalizeVisibility(body.Room.Visibility)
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
		if old.lease != nil || len(old.users) > 0 {
			body.Room.Visibility = old.room.Visibility
			body.Room.RoomName = old.room.RoomName
		} else {
			old.defaultRoomName = body.Room.RoomName
		}
		old.room = body.Room
		old.seen = s.now()
		old.ownerPending = body.OwnerPending
	} else {
		if len(s.rooms) >= 256 {
			fail(w, 503, "registry_full")
			return
		}
		s.rooms[body.RoomID] = &record{room: body.Room, defaultRoomName: body.Room.RoomName, seen: s.now(), ownerPending: body.OwnerPending, users: make(map[string]Principal)}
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
	if len(body.ReleasedAdmissions) > 0 && !s.auth {
		fail(w, 401, "unauthorized")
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
	if len(body.ReleasedAdmissions) > 32 {
		fail(w, 400, "too_many_releases")
		return
	}
	for _, release := range body.ReleasedAdmissions {
		if !validVerifier(release.TicketHash) || release.AdmissionAttemptID != "" && !validID(release.AdmissionAttemptID) {
			fail(w, 400, "invalid_release")
			return
		}
	}
	for _, release := range body.ReleasedAdmissions {
		s.releaseAdmissionLocked(room, release)
	}
	room.seen = s.now()
	room.room.CurrentPlayers = body.CurrentPlayers
	room.room.State = body.State
	room.ownerPending = body.OwnerPending
	assignment := Assignment{AllocationGeneration: room.generation}
	if l := room.lease; l != nil {
		if l.acked && body.CurrentPlayers > 0 && !body.OwnerPending {
			// Legacy owner-key admission has no consume receipt; do not resurrect a departed ticket owner.
			if !l.claimed {
				room.users[l.owner.UserID] = l.owner
			}
			l.claimed = true
			l.key = ""
			room.lease = nil
		}
		if !l.claimed {
			assignment = Assignment{Allocated: true, OwnerKeyVerifier: l.verifier, LeaseExpiresAtUTC: l.expires.UnixMilli(), AllocationGeneration: room.generation, Visibility: room.room.Visibility, RoomName: room.room.RoomName}
		}
	}
	if (body.State == "Idle" || body.State == "WaitingForPlayers") && body.CurrentPlayers == 0 && !body.OwnerPending && room.lease == nil {
		s.clearRoomLocked(room)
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
	if room := s.rooms[r.PathValue("roomId")]; room != nil {
		s.clearRoomLocked(room)
	}
	delete(s.rooms, r.PathValue("roomId"))
	s.mu.Unlock()
	w.WriteHeader(204)
}
func isPublicRoom(r *record) bool {
	return r.room.Visibility == "" || r.room.Visibility == "public"
}
func joinable(r *record) bool {
	return r.room.State == "WaitingForPlayers" && r.room.CurrentPlayers > 0 && r.room.CurrentPlayers < 4 && !r.ownerPending && (r.lease == nil || r.lease.acked)
}
func visible(r *record) bool {
	return isPublicRoom(r) && joinable(r)
}
func (s *Registry) allowResolveLocked(remoteAddr string) time.Duration {
	ip := remoteAddr
	if host, _, err := net.SplitHostPort(remoteAddr); err == nil && host != "" {
		ip = host
	}
	now := s.now()
	b, exists := s.resolveLimits[ip]
	if exists && !now.Before(b.expires) {
		delete(s.resolveLimits, ip)
		b, exists = resolveBucket{}, false
	}
	if !exists && len(s.resolveLimits) >= 4096 {
		return time.Minute
	}
	if b.count >= 30 {
		return b.expires.Sub(now)
	}
	if b.count == 0 {
		b.expires = now.Add(time.Minute)
	}
	b.count++
	s.resolveLimits[ip] = b
	return 0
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
	if wait := s.allowResolveLocked(r.RemoteAddr); wait > 0 {
		w.Header().Set("Retry-After", strconv.Itoa(max(1, int(wait.Seconds())+1)))
		fail(w, 429, "rate_limited")
		return
	}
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
			if !joinable(v) {
				break
			}
			write(w, 200, v.room)
			return
		}
	}
	fail(w, 404, "room_not_found")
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
