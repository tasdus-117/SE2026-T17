// Fixture placement in the isolated validation build; never copied into the product project.
using UnityEngine;
namespace SmallArena.Networking.Verification
{
    public static class CombatSmokeSetup
    {
        public static void Place(NetworkHealth actor, Vector3 point)
        { actor.GetComponent<ArenaNetworkTransform>().ServerTeleport(point, Quaternion.identity); }
    }
}
