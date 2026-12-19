package auth

import "net/http"

func (s *Service) completeTutorial(w http.ResponseWriter, r *http.Request) {
	user, err := s.AuthenticateAccessToken(r.Context(), bearer(r))
	if err != nil {
		fail(w, err)
		return
	}
	if !decodeBody(w, r, &struct{}{}, true) {
		return
	}
	_, err = s.store.db.ExecContext(r.Context(),
		`UPDATE users SET tutorial_status='completed' WHERE id=? AND tutorial_status='pending'`, user.ID)
	if err != nil {
		fail(w, err)
		return
	}
	reply(w, http.StatusNoContent, nil)
}
