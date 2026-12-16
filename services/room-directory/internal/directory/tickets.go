package directory

import (
	"context"
	"crypto/aes"
	"crypto/cipher"
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/base64"
	"encoding/hex"
	"fmt"
	"net/http"
	"strconv"
	"strings"
	"time"

	"smallarena/room-directory/internal/identity"
)

type UserAuthenticator interface {
	AuthenticateAccessToken(context.Context, string) (identity.User, error)
}
type Principal struct {
	UserID        string `json:"userId"`
	Username      string `json:"username"`
	DisplayName   string `json:"displayName"`
	AuthSessionID string `json:"authSessionId"`
}
type ticket struct {
	principal  Principal
	roomID     string
	generation uint64
	protocol   int
	expires    time.Time
	owner      bool
}
type TicketResponse struct {
	Ticket               string `json:"ticket"`
	ExpiresInSeconds     int    `json:"expiresInSeconds"`
	AllocationGeneration uint64 `json:"allocationGeneration"`
	Room                 Room   `json:"room"`
}

// Configure before serving requests; no database code runs while the registry is locked.
func (s *Registry) SetUserAuthenticator(a UserAuthenticator) {
	s.mu.Lock()
	s.usersAuth = a
	s.mu.Unlock()
}
func (s *Registry) authenticate(w http.ResponseWriter, r *http.Request) (Principal, bool) {
	s.mu.RLock()
	a := s.usersAuth
	s.mu.RUnlock()
	h := r.Header.Get("Authorization")
	if a == nil || !strings.HasPrefix(h, "Bearer ") {
		fail(w, 401, "unauthorized")
		return Principal{}, false
	}
	u, err := a.AuthenticateAccessToken(r.Context(), strings.TrimPrefix(h, "Bearer "))
	if err != nil || u.ID == "" || u.AuthSessionID == "" {
		fail(w, 401, "unauthorized")
		return Principal{}, false
	}
	return Principal{u.ID, u.Username, u.DisplayName, u.AuthSessionID}, true
}
func (s *Registry) clearRoomLocked(room *record) {
	id := room.room.RoomID
	for hash, t := range s.tickets {
		if t.roomID == id {
			delete(s.tickets, hash)
		}
	}
	for user, roomID := range s.quotas {
		if roomID == id {
			delete(s.quotas, user)
		}
	}
	for key, retry := range s.retries {
		if retry.roomID == id {
			delete(s.retries, key)
		}
	}
	room.users = make(map[string]Principal)
	room.admissionReceipts = nil
	room.lease = nil
	room.room.Visibility = "public"
	if room.defaultRoomName != "" {
		room.room.RoomName = room.defaultRoomName
	}
}
func (s *Registry) releasePendingQuotaLocked(t *ticket) {
	room := s.rooms[t.roomID]
	if room != nil {
		if _, active := room.users[t.principal.UserID]; active {
			return
		}
		if room.lease != nil && room.lease.owner.UserID == t.principal.UserID {
			return
		}
	}
	if s.quotas[t.principal.UserID] == t.roomID {
		delete(s.quotas, t.principal.UserID)
	}
}
func (s *Registry) newTicketLocked(p Principal, room *record, owner bool) (string, [32]byte, error) {
	if len(s.tickets) >= 2048 {
		return "", [32]byte{}, fmt.Errorf("ticket capacity")
	}
	var entropy [32]byte
	if _, err := rand.Read(entropy[:]); err != nil {
		return "", [32]byte{}, err
	}
	raw := base64.RawURLEncoding.EncodeToString(entropy[:])
	hash := sha256.Sum256([]byte(raw))
	expires := s.now().Add(30 * time.Second)
	if owner && room.lease.expires.Before(expires) {
		expires = room.lease.expires
	}
	s.tickets[hash] = &ticket{p, room.room.RoomID, room.generation, 5, expires, owner}
	s.quotas[p.UserID] = room.room.RoomID
	return raw, hash, nil
}

// Idempotency needs the original unconsumed ticket. Keep only an encrypted retry copy, separate from the hash-only ticket store.
func (s *Registry) sealTicket(raw, roomID string) ([]byte, error) {
	if s.retryCipher == nil {
		var key [32]byte
		if _, err := rand.Read(key[:]); err != nil {
			return nil, err
		}
		block, err := aes.NewCipher(key[:])
		if err != nil {
			return nil, err
		}
		s.retryCipher, err = cipher.NewGCM(block)
		if err != nil {
			return nil, err
		}
	}
	nonce := make([]byte, s.retryCipher.NonceSize())
	if _, err := rand.Read(nonce); err != nil {
		return nil, err
	}
	return s.retryCipher.Seal(nonce, nonce, []byte(raw), []byte(roomID)), nil
}
func (s *Registry) openTicket(l *lease, roomID string) (string, error) {
	n := s.retryCipher.NonceSize()
	if len(l.retryTicket) < n {
		return "", fmt.Errorf("missing retry ticket")
	}
	data, err := s.retryCipher.Open(nil, l.retryTicket[:n], l.retryTicket[n:], []byte(roomID))
	return string(data), err
}
func (s *Registry) issueTicket(w http.ResponseWriter, r *http.Request) {
	p, ok := s.authenticate(w, r)
	if !ok {
		return
	}
	var body struct {
		ProtocolVersion int    `json:"protocolVersion"`
		RoomCode        string `json:"roomCode,omitempty"`
	}
	if !decode(w, r, &body) {
		return
	}
	if body.ProtocolVersion != 5 {
		fail(w, 409, "protocol_mismatch")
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
	if !isPublicRoom(room) {
		if wait := s.allowResolveLocked(r.RemoteAddr); wait > 0 {
			w.Header().Set("Retry-After", strconv.Itoa(max(1, int(wait.Seconds())+1)))
			fail(w, 429, "rate_limited")
			return
		}
		code := strings.ToUpper(strings.TrimSpace(body.RoomCode))
		if !validCode(code) || subtle.ConstantTimeCompare([]byte(code), []byte(room.room.RoomCode)) != 1 {
			fail(w, 403, "room_code_required")
			return
		}
	}
	if room.room.State != "WaitingForPlayers" {
		fail(w, 409, "match_already_in_progress")
		return
	}
	if _, exists := s.quotas[p.UserID]; exists {
		fail(w, 409, "active_room_quota")
		return
	}
	if room.ownerPending || room.generation == 0 || max(room.room.CurrentPlayers, len(room.users)) == 0 || room.lease != nil && !room.lease.claimed {
		fail(w, 409, "owner_pending")
		return
	}
	pending := 0
	for _, t := range s.tickets {
		if t.roomID == room.room.RoomID && !t.owner {
			pending++
		}
	}
	if max(room.room.CurrentPlayers, len(room.users))+pending >= room.room.MaxPlayers {
		fail(w, 409, "room_full")
		return
	}
	raw, _, err := s.newTicketLocked(p, room, false)
	if err != nil {
		fail(w, 503, "service_unavailable")
		return
	}
	write(w, 201, TicketResponse{raw, 30, room.generation, room.room})
}
func (s *Registry) consumeTicket(w http.ResponseWriter, r *http.Request) {
	// Unlike legacy management routes, the new admission endpoint never opens when the server secret is absent.
	if !s.auth {
		fail(w, 401, "unauthorized")
		return
	}
	var body struct {
		AdmissionAttemptID   string `json:"admissionAttemptId,omitempty"`
		Ticket               string `json:"ticket"`
		RoomID               string `json:"roomId"`
		AllocationGeneration uint64 `json:"allocationGeneration"`
		ProtocolVersion      int    `json:"protocolVersion"`
	}
	if !decode(w, r, &body) {
		return
	}
	if len(body.Ticket) != 43 || body.AdmissionAttemptID != "" && !validID(body.AdmissionAttemptID) {
		fail(w, 401, "invalid_ticket")
		return
	}
	hash := sha256.Sum256([]byte(body.Ticket))
	s.mu.Lock()
	defer s.mu.Unlock()
	s.pruneLocked()
	t := s.tickets[hash]
	if t == nil {
		fail(w, 401, "invalid_ticket")
		return
	}
	room := s.rooms[t.roomID]
	if room == nil || t.roomID != body.RoomID || t.generation != body.AllocationGeneration || t.generation != room.generation || t.protocol != body.ProtocolVersion {
		fail(w, 409, "ticket_binding_mismatch")
		return
	}
	if room.room.State != "WaitingForPlayers" || room.room.CurrentPlayers >= room.room.MaxPlayers {
		fail(w, 409, "room_unavailable")
		return
	}
	if _, exists := room.users[t.principal.UserID]; exists {
		fail(w, 409, "already_admitted")
		return
	}
	if s.quotas[t.principal.UserID] != t.roomID {
		fail(w, 409, "active_room_quota")
		return
	}
	if len(room.users) >= room.room.MaxPlayers {
		fail(w, 409, "room_full")
		return
	}
	if t.owner {
		if room.lease == nil || !room.lease.acked || room.lease.generation != t.generation {
			fail(w, 409, "allocation_expired")
			return
		}
		room.lease.claimed = true
		room.lease.key = ""
		room.lease.retryTicket = nil
	} else if room.ownerPending {
		fail(w, 409, "owner_pending")
		return
	}
	room.users[t.principal.UserID] = t.principal
	if room.admissionReceipts == nil {
		room.admissionReceipts = make(map[[32]byte]admissionReceipt)
	}
	room.admissionReceipts[hash] = admissionReceipt{t.principal, body.AdmissionAttemptID}
	delete(s.tickets, hash)
	write(w, 200, t.principal)
}

// Management-only receipt release is idempotent and fenced to this allocation, not inferred from player counts.
func (s *Registry) releaseAdmissionLocked(room *record, release AdmissionRelease) {
	if release.AllocationGeneration != room.generation {
		return
	}
	bytes, err := hex.DecodeString(release.TicketHash)
	if err != nil || len(bytes) != 32 {
		return
	}
	var hash [32]byte
	copy(hash[:], bytes)
	if t := s.tickets[hash]; t != nil && t.roomID == room.room.RoomID && t.generation == room.generation {
		delete(s.tickets, hash)
		if t.owner && room.lease != nil && room.lease.ticketHash == hash {
			s.clearRoomLocked(room)
			return
		}
		s.releasePendingQuotaLocked(t)
	}
	if receipt, ok := room.admissionReceipts[hash]; ok && receipt.attemptID == release.AdmissionAttemptID {
		p := receipt.principal
		delete(room.admissionReceipts, hash)
		delete(room.users, p.UserID)
		if s.quotas[p.UserID] == room.room.RoomID {
			delete(s.quotas, p.UserID)
		}
	}
}
