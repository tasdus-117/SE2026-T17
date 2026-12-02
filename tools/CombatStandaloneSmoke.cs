// Copied into an isolated validation project only. Never part of the production player.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Mirror;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Networking.Verification;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.Verification
{
    public sealed class CombatStandaloneSmoke : MonoBehaviour
    {
        [Serializable] private sealed class Command
        { public int sequence = 0, slot = 0, kind = -1; public uint item = 0; public string action = ""; public float x = 0, z = 0; public float seconds = 0; }
        [Serializable] private sealed class Actor
        { public int slot, hp, ammo, bonus, durability; public uint id; public long life; public bool gun, club, pose, owns, hasweapon; public double cooldown; public string weapon; public Vector3 position, facing; }
        [Serializable] private sealed class Item
        { public uint id, actor; public ulong sequence; public int kind, ammo, durability; public bool flying, bullet, dropped; public Vector3 position, velocity; }
        [Serializable] private sealed class Snapshot
        { public string role, scene, phase, fault; public int command, members; public double now; public Actor[] actors; public Item[] items; }
        [Serializable] private sealed class Observed
        { public string type, role; public uint actor; public ulong sequence; public double serverTime, receivedAt, utc; public int damage; public bool thrown; public string weapon; }
        private string directory, role, fault = "";
        private ArenaNetworkManager manager;
        private int command;
        private bool entered;
        private double nextSample, started, movingUntil;
        private Vector2 move;
        private static string Arg(string flag)
        { var args = Environment.GetCommandLineArgs(); var i = Array.IndexOf(args, flag); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] private static void Launch()
        {
            if (Arg("--combat-smoke") == null) return;
            var root = new GameObject("Combat verification"); DontDestroyOnLoad(root); root.AddComponent<CombatStandaloneSmoke>();
        }
        private void Awake()
        {
            directory = Arg("--combat-results"); role = Arg("--combat-smoke"); Directory.CreateDirectory(directory);
            started = Time.realtimeSinceStartupAsDouble; Application.runInBackground = true; Application.targetFrameRate = 60;
            Application.logMessageReceived += Log;
            NetworkCombat.AttackObserved += Action; NetworkCombat.ImpactObserved += Impact;
        }
        private void Log(string text, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) fault = text + "\n" + stack; }
        private void Action(AttackExecutedEvent value) { Record("action", value); StartCoroutine(Capture("action-" + value.ShooterNetId + "-" + value.Sequence)); }
        private void Impact(AttackExecutedEvent value) { Record("impact", value); StartCoroutine(Capture("impact-" + value.ShooterNetId + "-" + value.Sequence)); }
        private void Record(string type, AttackExecutedEvent value)
        {
            File.AppendAllText(Path.Combine(directory, role + "-events.jsonl"), JsonUtility.ToJson(new Observed
            { type = type, role = role, actor = value.ShooterNetId, sequence = value.Sequence, serverTime = value.ServerTime,
                receivedAt = NetworkTime.time, utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d,
                damage = value.Damage, thrown = value.IsThrow, weapon = value.Weapon.ToString() }) + "\n");
        }
        private IEnumerator Capture(string label)
        {
            yield return new WaitForEndOfFrame();
            var pixels = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); pixels.Apply();
            // BMP needs only the installed Core module; no screenshot/image conversion package.
            var colors = pixels.GetPixels32(); var stride = (Screen.width * 3 + 3) & ~3;
            using (var file = new BinaryWriter(File.Create(Path.Combine(directory, role + "-" + label + ".bmp"))))
            {
                file.Write((ushort)0x4d42); file.Write(54 + stride * Screen.height); file.Write(0); file.Write(54);
                file.Write(40); file.Write(Screen.width); file.Write(Screen.height); file.Write((ushort)1); file.Write((ushort)24);
                file.Write(0); file.Write(stride * Screen.height); file.Write(0); file.Write(0); file.Write(0); file.Write(0);
                for (var y = 0; y < Screen.height; y++)
                {
                    for (var x = 0; x < Screen.width; x++) { var c = colors[y * Screen.width + x]; file.Write(c.b); file.Write(c.g); file.Write(c.r); }
                    for (var p = Screen.width * 3; p < stride; p++) file.Write((byte)0);
                }
            }
            Destroy(pixels);
        }
        private void Update()
        {
            try
            {
                if (Time.realtimeSinceStartupAsDouble - started > 600) { Application.Quit(); return; }
                if (manager == null) manager = NetworkManager.singleton as ArenaNetworkManager;
                if (!entered && manager != null && SceneManager.GetActiveScene().name == "MainMenu")
                {
                    var view = FindAnyObjectByType<LobbyRoomView>(); var menu = FindAnyObjectByType<MainMenuController>();
                    if (view == null || menu == null) return;
                    menu.OnMultiplayerClicked(); ((PortTransport)manager.transport).Port = ushort.Parse(Arg("--combat-port") ?? "7777");
                    if (role == "host") view.HostButton.onClick.Invoke();
                    else { view.Address.text = "127.0.0.1"; view.JoinButton.onClick.Invoke(); }
                    entered = true;
                }
                var local = NetworkClient.localPlayer;
                if (local != null)
                {
                    local.GetComponent<PlayerController>().enabled = false;
                    local.GetComponent<NetworkCombatInput>().enabled = false;
                    local.GetComponent<HeldFireInput>().enabled = false;
                    if (movingUntil > 0)
                    {
                        local.GetComponent<NetworkMovement>().SubmitInput(Time.realtimeSinceStartupAsDouble < movingUntil ? move : Vector2.zero, false);
                        if (Time.realtimeSinceStartupAsDouble >= movingUntil) movingUntil = 0;
                    }
                }
                var path = Path.Combine(directory, role + "-command-" + (command + 1) + ".json");
                if (File.Exists(path))
                {
                    var value = JsonUtility.FromJson<Command>(File.ReadAllText(path));
                    command = value.sequence; Execute(value);
                }
                if (Time.realtimeSinceStartupAsDouble >= nextSample) { nextSample = Time.realtimeSinceStartupAsDouble + .02; Publish(); }
            }
            catch (Exception error) { fault = error.ToString(); Publish(); Application.Quit(1); }
        }
        private void Execute(Command value)
        {
            var local = NetworkClient.localPlayer;
            switch (value.action)
            {
                case "ready": FindAnyObjectByType<LobbyRoomView>().ReadyButton.onClick.Invoke(); break;
                case "start": FindAnyObjectByType<LobbyRoomView>().StartButton.onClick.Invoke(); break;
                case "arrange": Arrange(value.x > .5f, value.seconds > 0 ? value.seconds : 5); break;
                case "atPickup":
                    var actor = Actors().Single(h => h.SlotIndex == value.slot);
                    var loot = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>())
                        .Where(i => i != null && !i.IsFlying && !i.IsBullet && !i.IsCollected && (value.kind < 0 || (int)i.Kind == value.kind)
                            && (value.item == 0 || i.netId == value.item))
                        .OrderBy(i => (i.transform.position - actor.transform.position).sqrMagnitude).First();
                    CombatSmokeSetup.Place(actor, loot.transform.position + Vector3.up * .74f); break;
                case "pickup":
                    var item = NetworkClient.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).Where(i => i != null && !i.IsFlying && !i.IsBullet && !i.IsCollected
                            && (value.kind < 0 || (int)i.Kind == value.kind) && (value.item == 0 || i.netId == value.item))
                        .OrderBy(i => Vector3.Distance(i.transform.position, local.transform.position)).FirstOrDefault();
                    if (item != null) local.GetComponent<NetworkPlayer>().RequestPickup(item.netId); break;
                case "shoot": local.GetComponent<NetworkShotIntentAdapter>().SubmitAim(value.x, value.z); break;
                case "face": local.GetComponent<NetworkCombat>().RequestFacing(new Vector3(value.x, 0, value.z)); break;
                case "throw": local.GetComponent<NetworkCombat>().RequestThrow(); break;
                case "switch": local.GetComponent<NetworkPlayer>().RequestWeaponSwitch(); break;
                case "melee": local.GetComponent<NetworkPlayer>().RequestAttack(Vector3.forward); break;
                case "move": move = new Vector2(value.x, value.z); movingUntil = Time.realtimeSinceStartupAsDouble + value.seconds; break;
                case "capture": StartCoroutine(Capture("manual-" + command)); break;
                case "leave": FindAnyObjectByType<InGameMenuController>().LeaveMatch(); break;
                case "shutdown": Application.Quit(); break;
                default: throw new InvalidOperationException("Unknown combat smoke command: " + value.action);
            }
        }
        private static NetworkHealth[] Actors() => NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkHealth>()).Where(i => i != null && i.IsLifecycleBound).OrderBy(i => i.SlotIndex).ToArray();
        private static void Arrange(bool sideways, float distance)
        {
            if (!NetworkServer.active) throw new InvalidOperationException("Server fixture only.");
            var actors = Actors(); var floor = FindAnyObjectByType<ArenaObstacles>().FloorCollider.bounds;
            var y = floor.max.y + 1.04f;
            Physics.SyncTransforms();
            for (var z = floor.min.z + 2; z < floor.max.z - (sideways ? 2 : distance + 1); z += 2)
                for (var x = floor.min.x + 2; x < floor.max.x - (sideways ? distance + 1 : 2); x += 2)
                {
                    var a = new Vector3(x, y, z); var b = a + (sideways ? Vector3.right : Vector3.forward) * distance;
                    if (Physics.CheckBox((a + b) * .5f, sideways ? new Vector3(distance * .5f + .7f, .8f, .8f) : new Vector3(.8f, .8f, distance * .5f + .7f), Quaternion.identity, 1 << 6, QueryTriggerInteraction.Ignore)) continue;
                    CombatSmokeSetup.Place(actors[0], a);
                    CombatSmokeSetup.Place(actors[1], b); return;
                }
            throw new InvalidOperationException("No clear production arena lane.");
        }
        private void Publish()
        {
            var identities = NetworkClient.spawned.Values.Where(i => i != null).ToArray();
            var state = identities.Select(i => i.GetComponent<NetworkMatchController>()).FirstOrDefault(i => i != null);
            var snapshot = new Snapshot { role = role, scene = SceneManager.GetActiveScene().name, phase = state != null ? state.Phase.ToString() : "None",
                fault = fault, command = command, members = manager?.CurrentRoom.Members?.Length ?? 0, now = NetworkTime.time,
                actors = identities.Select(i => i.GetComponent<NetworkHealth>()).Where(i => i != null).OrderBy(i => i.SlotIndex).Select(h =>
                { var visual = h.GetComponentInChildren<BeanVisual>(); return new Actor { slot = h.SlotIndex, hp = h.CurrentHealth, ammo = h.Ammunition,
                    bonus = h.DamageBonus, owns = h.OwnsRangedWeapon, durability = h.Durability, hasweapon = h.HasEquippedWeapon,
                    cooldown = h.GetComponent<NetworkCombat>().CooldownRemaining, weapon = h.WeaponMode.ToString(), life = h.LifeId, id = h.netId,
                    position = h.transform.position, facing = h.GetComponent<NetworkCombat>().FacingDirection,
                    gun = visual != null && visual.GunVisible, club = visual != null && visual.WeaponVisible, pose = visual != null && visual.CombatPoseActive }; }).ToArray(),
                items = identities.Select(i => i.GetComponent<NetworkLootItem>()).Where(i => i != null).Select(i => new Item
                { id = i.netId, actor = i.FlightActor, sequence = i.FlightSequence, kind = (int)i.Kind, ammo = i.StoredAmmo, durability = i.StoredDurability,
                    flying = i.IsFlying, bullet = i.IsBullet, dropped = i.IsDroppedWeapon, position = i.transform.position, velocity = i.FlightVelocity }).ToArray() };
            File.AppendAllText(Path.Combine(directory, role + "-frames.jsonl"), JsonUtility.ToJson(snapshot) + "\n");
        }
        private void OnDestroy()
        { Application.logMessageReceived -= Log; NetworkCombat.AttackObserved -= Action; NetworkCombat.ImpactObserved -= Impact; }
    }
}
