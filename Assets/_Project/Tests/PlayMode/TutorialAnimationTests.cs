using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Player;
using SmallArena.Server.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace SmallArena.Tests.PlayMode
{
    public sealed class TutorialAnimationTests : InputTestFixture
    {
        private static IEnumerator Frames(int n) { while (n-- > 0) yield return null; }
        private static float Weight(BeanVisual visual, string field) =>
            (float)typeof(BeanVisual).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(visual);

        [UnityTest]
        public IEnumerator OfflinePlayerUsesTheSameLocomotionAndAttackPoses()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            var oldDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            try
            {
                for (int mode = 0; mode < 2; mode++)
                {
                    if (mode == 0) SceneNavigation.LoadSinglePlayer();
                    else typeof(SceneNavigation).GetMethod("LoadTutorial", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                    yield return Frames(8);
                    var coach = Object.FindAnyObjectByType<TutorialView>();
                    var arena = Object.FindAnyObjectByType<TutorialArena>();
                    GameObject player;
                    Transform target;
                    if (mode == 0)
                    {
                        var match = OfflineMatchCoordinator.Active;
                        foreach (var c in match.Combatants) if (c.BotBrain != null) c.BotBrain.enabled = false;
                        match.AdvanceClockForTesting(12);
                        player = match.Combatants[0].Root;
                        target = match.Combatants[1].Root.transform;
                    }
                    else
                    {
                        // Exercise the actual timeout and retry handlers before repeating the movement drills.
                        typeof(TutorialView).GetField("deadline", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(coach, 0d);
                        yield return Frames(3);
                        coach.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<TMP_Text>().text == "Retry Island").onClick.Invoke();
                        yield return Frames(5);
                        InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(40, 0));
                        player = arena.Player.gameObject;
                        target = GameObject.Find("Bot").transform;
                    }
                    var visual = player.GetComponentInChildren<BeanVisual>();
                    var combat = player.GetComponent<CombatController>();
                    yield return Frames(20);
                    Assert.That(visual.DisplayedSlot, Is.Zero);
                    Assert.That(combat.HasEquippedWeapon, Is.False);
                    Assert.That(Weight(visual,"walkWeight"), Is.LessThan(.1f));
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                    float walk = 0;
                    for (int i = 0; i < 22; ++i) { yield return null; walk = Mathf.Max(walk, Weight(visual,"walkWeight")); }
                    Assert.That(walk, Is.GreaterThan(.3f), "walk mode " + mode);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return Frames(45);
                    Assert.That(Weight(visual,"walkWeight"), Is.LessThan(.1f));
                    if (mode == 1)
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.RightShift));
                        float speed = 0;
                        var speedField = typeof(BeanVisual).GetField("velocity", BindingFlags.Instance | BindingFlags.NonPublic);
                        for (var frame = 0; frame < 14; ++frame)
                        {
                            yield return null;
                            var velocity = (Vector3)speedField.GetValue(visual);
                            speed = Mathf.Max(speed, new Vector2(velocity.x, velocity.z).magnitude);
                        }
                        Assert.That(speed, Is.GreaterThan(5.2f), "Visual locomotion samples sprint speed.");
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                        yield return Frames(80);
                    }
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                    yield return Frames(2);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    float air = 0, landing = 0;
                    for (int i = 0; i < 60; ++i)
                    {
                        yield return null;
                        air = Mathf.Max(air, Weight(visual,"airWeight"));
                        landing = Mathf.Max(landing, Weight(visual,"landingTime"));
                    }
                    Assert.That(air, Is.GreaterThan(.4f), "jump mode " + mode);
                    Assert.That(landing, Is.Positive, "landing mode " + mode);
                    var facing = Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up).normalized;
                    for (int shot = 0; shot < 2; ++shot)
                    {
                        var body = player.GetComponent<CharacterController>();
                        body.enabled = false;
                        player.transform.position = target.position + facing * (shot == 0 ? 1.35f : -1.35f);
                        body.enabled = true;
                        Physics.SyncTransforms();
                        yield return Frames(8);
                        InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 1 });
                        yield return Frames(3);
                        Assert.That(visual.CombatPoseActive, Is.True, "left click mode " + mode + " shot " + shot);
                        InputSystem.QueueStateEvent(mouse, new MouseState());
                        yield return new WaitForSecondsRealtime(1.1f);
                        yield return Frames(70);
                        if (mode == 1)
                            Assert.That(coach.GetComponentsInChildren<TMP_Text>().Single(label => label.name == "Tutorial prompt").text,
                                Does.Contain(shot == 0 ? "to slap" : "three times"));
                    }
                    if (mode == 1)
                    {
                        for (var tap = 0; tap < 3; tap++)
                        {
                            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 2 });
                            yield return Frames(2);
                            InputSystem.QueueStateEvent(mouse, new MouseState());
                            yield return Frames(16);
                        }
                        Assert.That(visual.CombatPoseActive, Is.True);
                        Assert.That(coach.GetComponentsInChildren<TMP_Text>().Single(label => label.name == "Tutorial prompt").text,
                            Is.EqualTo("Island complete"), "The finisher plays on the current island.");
                        yield return Frames(40);
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                        yield return Frames(12);
                        Assert.That(Weight(visual,"walkWeight"), Is.GreaterThan(.3f), "walk on next island");
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    }
                }
            }
            finally { Time.captureDeltaTime = oldDelta; }
        }

        [UnityTearDown]
        public IEnumerator UnloadArena()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.name != "Arena_MVP") yield break;
            SceneManager.SetActiveScene(SceneManager.CreateScene("Animation test cleanup"));
            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
