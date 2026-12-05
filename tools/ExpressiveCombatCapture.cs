// Opt-in rendered QA driver. Temporarily copied into Client for a validation build only.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Mirror;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.Verification
{
    public sealed class ExpressiveCombatCapture : MonoBehaviour
    {
        [Serializable] private sealed class Command
        { public string action="", label=""; public int sequence=0, slot=0, kind=0, fps=60; public float x=0,z=0,distance=1.2f,seconds=0; public uint item=0; }
        [Serializable] private sealed class Actor
        { public uint id; public int slot,hp,uses,kind; public long life; public double protection,cooldown; public Vector3 position; public bool dead,angel; }
        [Serializable] private sealed class Item
        { public uint id; public int kind,ammo,durability; public bool flying,dropped; public Vector3 position; }
        [Serializable] private sealed class State
        { public int command,members,frame; public string role,scene,phase,label,fault; public double time,utc,fps; public Actor[] actors; public Item[] items; }
        private string role,dir,label="Starting",fault="";
        private ArenaNetworkManager manager;
        private int command,frame,frames;
        private double nextCapture,nextSample,moveUntil,fpsAt;
        private float moveX,moveZ;
        private bool entered,recording;
        private Keyboard keyboard;
        private GameObject focusedOfflinePlayer;
        private static string Arg(string name)
        { var args=Environment.GetCommandLineArgs();var i=Array.IndexOf(args,name);return i>=0 && i+1<args.Length?args[i+1]:null; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] private static void Boot()
        { if(Arg("--expressive-qa")!=null){var root=new GameObject("Expressive combat QA");DontDestroyOnLoad(root);root.AddComponent<ExpressiveCombatCapture>();} }
        private void Awake()
        {
            role=Arg("--expressive-qa");dir=Arg("--expressive-results");Directory.CreateDirectory(dir);
            Application.runInBackground=true;QualitySettings.vSyncCount=0;Application.targetFrameRate=60;
            Application.logMessageReceived+=Log;StartCoroutine(CaptureFrames());
            NetworkCombat.AttackObserved+=RecordAction;NetworkCombat.ImpactObserved+=RecordImpact;
            keyboard=InputSystem.AddDevice<Keyboard>();
        }
        private void Log(string message,string stack,LogType type)
        { if(type==LogType.Exception || type==LogType.Error || type==LogType.Assert)fault=message+"\n"+stack; }
        private void RecordAction(AttackExecutedEvent e)=>Record("action",e);
        private void RecordImpact(AttackExecutedEvent e)=>Record("impact",e);
        private void Record(string type,AttackExecutedEvent e)
        { File.AppendAllText(Path.Combine(dir,role+"-events.jsonl"),"{\"type\":\""+type+"\",\"received\":"+NetworkTime.time.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",\"attack\":"+JsonUtility.ToJson(e)+"}\n"); }
        private GameObject OfflinePlayer()=>SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r=>r.name=="Player");
        private NetworkHealth[] ServerActors()=>NetworkServer.spawned.Values.Select(i=>i.GetComponent<NetworkHealth>()).Where(h=>h!=null && h.IsLifecycleBound).OrderBy(h=>h.SlotIndex).ToArray();
        private void Place(NetworkHealth h,Vector3 position)
        {
            if(!NetworkServer.active)throw new InvalidOperationException("Server fixture only");
            var replication=h.GetComponent("ArenaNetworkTransform");
            replication.GetType().GetMethod("ServerTeleport",new[]{typeof(Vector3),typeof(Quaternion)}).Invoke(replication,new object[]{position,Quaternion.identity});
        }
        private void Update()
        {
            frames++;
            if(manager==null)manager=NetworkManager.singleton as ArenaNetworkManager;
            if(!entered && SceneManager.GetActiveScene().name=="MainMenu")
            {
                var menu=FindAnyObjectByType<MainMenuController>();if(menu==null)return;
                if(role=="offline")menu.OnSinglePlayerClicked();
                else if(manager!=null){menu.OnMultiplayerClicked();((PortTransport)manager.transport).Port=27973;if(role=="host")manager.HostRoom();else manager.JoinRoom("127.0.0.1");}
                else return;
                entered=true;
            }
            var local=NetworkClient.localPlayer;
            var offline=role=="offline"?OfflinePlayer():null;
            if(offline!=null && focusedOfflinePlayer!=offline)
            {
                focusedOfflinePlayer=offline;
                offline.GetComponent<SmallArena.Input.PlayerInputHandler>().SendMessage("OnApplicationFocus",true,SendMessageOptions.DontRequireReceiver);
            }
            if(local!=null)
            {
                local.GetComponent<PlayerController>().enabled=false;
                local.GetComponent<NetworkCombatInput>().enabled=false;
                local.GetComponent<HeldFireInput>().enabled=false;
                if(moveUntil>0){local.GetComponent<NetworkMovement>().SubmitInput(Time.realtimeSinceStartupAsDouble<moveUntil?new Vector2(moveX,moveZ):Vector2.zero,false);if(Time.realtimeSinceStartupAsDouble>=moveUntil)moveUntil=0;}
            }
            var path=Path.Combine(dir,role+"-command-"+(command+1)+".json");
            if(File.Exists(path))try{var value=JsonUtility.FromJson<Command>(File.ReadAllText(path));Execute(value);command=value.sequence;}catch(Exception e){fault=e.ToString();}
            if(Time.realtimeSinceStartupAsDouble>=nextSample){nextSample=Time.realtimeSinceStartupAsDouble+.05;Publish();}
        }
        private void Execute(Command c)
        {
            if(c.label!="")label=c.label;
            var local=NetworkClient.localPlayer;
            switch(c.action)
            {
                case "ready":manager.RequestReady(true);break;
                case "start":manager.RequestRoomStart();break;
                case "record":recording=true;break;
                case "stopRecord":recording=false;break;
                case "fps":Application.targetFrameRate=c.fps;break;
                case "arrange":
                    var a=ServerActors();var bounds=FindAnyObjectByType<ArenaObstacles>().FloorCollider.bounds;
                    var y=bounds.max.y+1.04f;
                    var found=false;
                    for(float z=bounds.min.z+3;z<bounds.max.z-3 && !found;z+=2)
                        for(float x=bounds.min.x+3;x<bounds.max.x-c.distance-2 && !found;x+=2)
                        {
                            var p=new Vector3(x,y,z);var q=p+Vector3.right*c.distance;
                            if(Physics.CheckBox((p+q)*.5f,new Vector3(c.distance*.5f+.7f,.8f,.8f),Quaternion.identity,1<<6,QueryTriggerInteraction.Ignore))continue;
                            Place(a[0],p);Place(a[1],q);found=true;
                        }
                    if(!found)throw new Exception("No clear lane");break;
                case "atPickup":
                    var loot=NetworkServer.spawned[c.item].GetComponent<NetworkLootItem>();Place(ServerActors()[c.slot],loot.transform.position+Vector3.up*.74f);break;
                case "pickup":local.GetComponent<NetworkPlayer>().RequestPickup(c.item);break;
                case "shoot":local.GetComponent<NetworkShotIntentAdapter>().SubmitAim(c.x,c.z);break;
                case "face":local.GetComponent<NetworkCombat>().RequestFacing(new Vector3(c.x,0,c.z));break;
                case "throw":local.GetComponent<NetworkCombat>().RequestThrow();break;
                case "move":moveX=c.x;moveZ=c.z;moveUntil=Time.realtimeSinceStartupAsDouble+c.seconds;break;
                case "camera":
                    var camera=Camera.main;if(camera==null)break;
                    var follow=FindAnyObjectByType<ThirdPersonCameraController>();if(follow!=null)follow.enabled=false;
                    var actors=NetworkClient.spawned.Values.Select(i=>i.GetComponent<NetworkHealth>()).Where(h=>h!=null).ToArray();
                    var offlineActors=role=="offline"?SceneManager.GetActiveScene().GetRootGameObjects().Where(r=>r.name=="Player" || r.name=="Bot").ToArray():Array.Empty<GameObject>();
                    var focus=actors.Length>0?actors.Aggregate(Vector3.zero,(p,h)=>p+h.transform.position)/actors.Length:offlineActors.Aggregate(Vector3.zero,(p,r)=>p+r.transform.position)/offlineActors.Length;
                    camera.transform.position=focus+(role=="offline"?new Vector3(4,2.6f,3.8f):new Vector3(1.8f,2.6f,5.5f));camera.transform.LookAt(focus);break;
                case "offlinePickup":
                    var player=OfflinePlayer();var item=FindObjectsByType<MonoBehaviour>().OfType<ICombatLootPresentationSource>().First(i=>i.Kind==(CombatPickupKind)c.kind && !i.IsFlying && !i.IsCollected);
                    var point=((Component)item).transform.position;var controller=player.GetComponent<CharacterController>();controller.enabled=false;player.transform.position=point+Vector3.up*.74f;controller.enabled=true;
                    ((Component)item).GetType().GetMethod("TryCollect").Invoke(item,new object[]{player.GetComponents<MonoBehaviour>().First(b=>b is IShotIntentSink),player.transform.position});break;
                case "offlineArrange":
                    var roots=SceneManager.GetActiveScene().GetRootGameObjects();var p0=roots.First(r=>r.name=="Player");var b0=roots.First(r=>r.name=="Bot");
                    var cc=p0.GetComponent<CharacterController>();cc.enabled=false;p0.transform.position=b0.transform.position-Vector3.forward*c.distance;cc.enabled=true;break;
                case "offlineShoot":
                    var shooter=OfflinePlayer();var combat=shooter.GetComponent<ICombatPresentationSource>();
                    var trace=CombatRaycastTrace.Trace(shooter.transform,shooter.transform.position+Vector3.up*.25f,new Vector3(c.x,0,c.z),(float)WeaponProfile.For(combat.EquippedKind).Range);
                    var bodies=FindObjectsByType<Collider>().Where(b=>b.gameObject.layer==8).Select(b=>b.GetType().Name+" enabled="+b.enabled+" active="+b.gameObject.activeInHierarchy+" bounds="+b.bounds);
                    File.AppendAllText(Path.Combine(dir,"offline-trace.txt"),"BEFORE "+Time.timeAsDouble+" contact="+trace.Contact+" collider="+(trace.Collider!=null?trace.Collider.name:"none")+" point="+trace.Point+" bodies="+string.Join(";",bodies)+"\n");
                    shooter.GetComponent<IShotIntentSink>().SubmitAim(c.x,c.z);break;
                case "offlineWakeBot":
                    var bot=SceneManager.GetActiveScene().GetRootGameObjects().First(r=>r.name=="Bot");
                    bot.GetComponent<CharacterController>().Move(Vector3.zero);Physics.SyncTransforms();break;
                case "offlineThrow":
                    var source=OfflinePlayer().GetComponent<ICombatPresentationSource>();((Component)source).GetType().GetMethod("TryThrow").Invoke(source,new object[]{c.x,c.z});break;
                case "offlineMove":
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState(c.x>0?Key.D:c.x<0?Key.A:c.z>0?Key.W:c.z<0?Key.S:Key.None));InputSystem.Update();break;
                case "replay":SceneNavigation.LoadSinglePlayer();break;
                case "quit":Application.Quit();break;
            }
        }
        private IEnumerator CaptureFrames()
        {
            while(true)
            {
                yield return new WaitForEndOfFrame();
                if(!recording || Time.realtimeSinceStartupAsDouble<nextCapture)continue;
                nextCapture=Time.realtimeSinceStartupAsDouble+.1;
                var texture=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
                texture.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);texture.Apply();
                var file=role+"-"+(frame++).ToString("D05")+".rgb";
                File.WriteAllBytes(Path.Combine(dir,file),texture.GetRawTextureData());Destroy(texture);
                File.WriteAllText(Path.Combine(dir,role+"-size.txt"),Screen.width+","+Screen.height);
                File.AppendAllText(Path.Combine(dir,role+"-capture.csv"),file+","+Time.realtimeSinceStartupAsDouble.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+label+"\n");
            }
        }
        private void Publish()
        {
            var actors=NetworkClient.spawned.Values.Select(i=>i.GetComponent<NetworkHealth>()).Where(h=>h!=null).ToArray();
            var match=FindAnyObjectByType<NetworkMatchController>();
            var now=Time.realtimeSinceStartupAsDouble;
            var offline=role=="offline" && SceneManager.GetActiveScene().name=="Arena_MVP"
                ? SceneManager.GetActiveScene().GetRootGameObjects().Where(r=>r.name=="Player" || r.name=="Bot").ToArray():Array.Empty<GameObject>();
            var state=new State{role=role,scene=SceneManager.GetActiveScene().name,command=command,members=manager?.CurrentRoom.Members?.Length??0,
                phase=match!=null?match.Phase.ToString():"Offline",label=label,fault=fault,time=now,utc=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000d,frame=frame,
                fps=now>fpsAt?frames/(now-fpsAt):0,
                actors=actors.Select(h=>new Actor{id=h.netId,slot=h.SlotIndex,hp=h.CurrentHealth,uses=h.RemainingWeaponUses,kind=(int)h.WeaponKind,life=h.LifeId,protection=h.ProtectionUntil-NetworkTime.time,cooldown=h.GetComponent<NetworkCombat>().CooldownRemaining,position=h.transform.position,dead=h.IsDead,
                    angel=h.GetComponentInChildren<BeanVisual>().transform.Find("Angel").gameObject.activeSelf})
                    .Concat(offline.Select(r=>{var hp=r.GetComponent<IHealthSource>();var combat=r.GetComponent<ICombatPresentationSource>();var motion=r.GetComponent<ICombatMotionSource>();
                        return new Actor{slot=r.name=="Player"?0:1,hp=hp.CurrentHealth,uses=combat?.RemainingUses??0,kind=(int)(combat?.EquippedKind??WeaponKind.Unarmed),protection=(motion?.ProtectionUntil??0)-Time.timeAsDouble,
                            cooldown=combat?.CooldownRemaining??0,position=r.transform.position,dead=hp.CurrentHealth<=0,angel=r.GetComponentInChildren<BeanVisual>().transform.Find("Angel").gameObject.activeSelf};})).ToArray(),
                items=NetworkClient.spawned.Values.Select(i=>i.GetComponent<NetworkLootItem>()).Where(i=>i!=null && !i.IsBullet).Select(i=>new Item{id=i.netId,kind=(int)i.Kind,ammo=i.StoredAmmo,durability=i.StoredDurability,flying=i.IsFlying,dropped=i.IsDroppedWeapon,position=i.transform.position}).ToArray()};
            File.AppendAllText(Path.Combine(dir,role+"-state.jsonl"),JsonUtility.ToJson(state)+"\n");frames=0;fpsAt=now;
        }
        private void OnDestroy(){Application.logMessageReceived-=Log;NetworkCombat.AttackObserved-=RecordAction;NetworkCombat.ImpactObserved-=RecordImpact;}
    }
}
