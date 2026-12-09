// Package identity contains verified claims shared by auth and the room control plane.
package identity

type User struct {
	ID            string `json:"id"`
	Username      string `json:"username"`
	DisplayName   string `json:"displayName"`
	AuthSessionID string `json:"-"`
}
