package directory

import (
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"net/http"
	"sort"
	"strings"
	"time"
)

type retryKey struct{ user, key string }
type retryAllocation struct {
	roomID  string
	lease   *lease
	expires time.Time
}

func (s *Registry) allocate(w http.ResponseWriter, r *http.Request) {
	p, ok := s.authenticate(w, r)
	if !ok {
		return
	}
	var body struct {
		ProtocolVersion int    `json:"protocolVersion"`
		Visibility      string `json:"visibility,omitempty"`
		RoomName        string `json:"roomName,omitempty"`
	}
	if !decode(w, r, &body) {
		return
	}
	if body.ProtocolVersion != 0 && body.ProtocolVersion != 5 {
		fail(w, 409, "protocol_mismatch")
		return
	}
	visibility, visOk := normalizeVisibility(body.Visibility)
	if !visOk {
		fail(w, 400, "invalid_request")
		return
	}
	requestedName := strings.TrimSpace(body.RoomName)
	if requestedName != "" && !validCustomRoomName(requestedName) {
		fail(w, 400, "invalid_request")
		return
	}
	key, provided := r.Header["Idempotency-Key"]
	idempotency := ""
	if provided {
		if len(key) != 1 || len(key[0]) < 1 || len(key[0]) > 128 {
			fail(w, 400, "invalid_idempotency_key")
			return
		}
		idempotency = key[0]
		for _, c := range idempotency {
			if c < 32 || c > 126 {
				fail(w, 400, "invalid_idempotency_key")
				return
			}
		}
	}
	s.mu.Lock()
	s.pruneLocked()
	var chosen *record
	var l *lease
	if previous, exists := s.retries[retryKey{p.UserID, idempotency}]; provided && exists {
		chosen = s.rooms[previous.roomID]
		l = previous.lease
		if chosen == nil || chosen.lease != l || l.owner.AuthSessionID != p.AuthSessionID || l.claimed {
			s.mu.Unlock()
			fail(w, 409, "allocation_expired")
			return
		}
	} else {
		if _, exists := s.quotas[p.UserID]; exists {
			s.mu.Unlock()
			fail(w, 409, "active_room_quota")
			return
		}
		if provided && len(s.retries) >= 4096 {
			s.mu.Unlock()
			fail(w, 503, "service_unavailable")
			return
		}
		ids := make([]string, 0, len(s.rooms))
		for id := range s.rooms {
			ids = append(ids, id)
		}
		sort.Strings(ids)
		for _, id := range ids {
			room := s.rooms[id]
			if room.room.State == "WaitingForPlayers" && room.room.CurrentPlayers == 0 && !room.ownerPending && room.lease == nil && len(room.users) == 0 {
				chosen = room
				break
			}
		}
		if chosen == nil {
			s.mu.Unlock()
			fail(w, 503, "no_available_rooms")
			return
		}
		if s.nextGeneration == ^uint64(0) {
			s.mu.Unlock()
			fail(w, 503, "service_unavailable")
			return
		}
		var entropy [32]byte
		if _, err := rand.Read(entropy[:]); err != nil {
			s.mu.Unlock()
			fail(w, 503, "service_unavailable")
			return
		}
		ownerKey := base64.RawURLEncoding.EncodeToString(entropy[:])
		hash := sha256.Sum256([]byte(ownerKey))
		s.nextGeneration++
		chosen.generation = s.nextGeneration
		chosen.room.Visibility = visibility
		if requestedName != "" {
			chosen.room.RoomName = requestedName
		} else if chosen.defaultRoomName != "" {
			chosen.room.RoomName = chosen.defaultRoomName
		}
		l = &lease{key: ownerKey, verifier: hex.EncodeToString(hash[:]), expires: s.now().Add(30 * time.Second), done: make(chan struct{}), owner: p, generation: chosen.generation}
		chosen.lease = l
		raw, ticketHash, err := s.newTicketLocked(p, chosen, true)
		if err == nil {
			l.ticketHash = ticketHash
			l.retryTicket, err = s.sealTicket(raw, chosen.room.RoomID)
		}
		if err != nil {
			s.clearRoomLocked(chosen)
			s.mu.Unlock()
			fail(w, 503, "service_unavailable")
			return
		}
		if provided {
			s.retries[retryKey{p.UserID, idempotency}] = retryAllocation{chosen.room.RoomID, l, s.now().Add(60 * time.Second)}
		}
	}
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
	if s.rooms[id] != chosen || chosen.lease != l || !l.acked || l.claimed || s.tickets[l.ticketHash] == nil {
		fail(w, 409, "allocation_expired")
		return
	}
	raw, err := s.openTicket(l, id)
	if err != nil {
		fail(w, 503, "service_unavailable")
		return
	}
	seconds := int(l.expires.Sub(s.now()).Seconds())
	write(w, 200, Allocation{Room: chosen.room, OwnerKey: l.key, ExpiresInSeconds: seconds, LeaseExpiresInSeconds: seconds, AllocationGeneration: l.generation, AdmissionTicket: raw})
}
