package directory

import (
	"strings"
	"testing"
)

func TestM54ESingleUseCrossRoomAndExpiredTickets(t *testing.T) {
	f := newTicketFixture(t)
	a := f.allocate(t, "user-owner", "")
	wrong := ticketBody(a, a.AdmissionTicket)
	wrong["roomId"] = strings.Repeat("f", 32)
	if w := request(t, f.h, "POST", "/v1/internal/tickets/consume", wrong, "secret"); w.Code != 409 {
		t.Fatal("cross-room ticket accepted", w.Code)
	}
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 200 {
		t.Fatal(w.Code)
	}
	if w := consume(t, f, a, a.AdmissionTicket); w.Code != 401 {
		t.Fatal("replayed ticket accepted", w.Code)
	}
	if w := request(t, f.h, "POST", "/v1/rooms/"+a.RoomID+"/heartbeat", Heartbeat{State: "WaitingForPlayers", CurrentPlayers: 1}, "secret"); w.Code != 200 {
		t.Fatal(w.Code)
	}
	j := issue(t, f, "user-joiner")
	f.clock.Add(31)
	if w := consume(t, f, a, j.Ticket); w.Code != 401 {
		t.Fatal("expired ticket accepted", w.Code)
	}
}
