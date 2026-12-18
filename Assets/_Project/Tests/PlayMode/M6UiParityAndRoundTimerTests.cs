#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6UiParityAndRoundTimerTests
    {
        private GameObject hud;
        private Sample state;
        [SetUp] public void Setup()
        {
            state = new Sample(); MatchHudRegistry.RegisterOffline(state);
            hud = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/UI/NetworkHUD.prefab"));
        }
        [TearDown] public void Cleanup()
        { Object.DestroyImmediate(hud); MatchHudRegistry.UnregisterOffline(state); }
        [TestCase(60, "01:00", false)]
        [TestCase(90, "01:30", false)]
        [TestCase(120, "02:00", false)]
        [TestCase(180, "03:00", false)]
        [TestCase(300, "05:00", false)]
        [TestCase(10.01, "00:11", false)]
        [TestCase(10, "00:10", true)]
        [TestCase(5, "00:05", true)]
        [TestCase(.1, "00:01", true)]
        [TestCase(0, "00:00", false)]
        public void Timer_IsBorderlessAndWarnsForFinalTenSeconds(double time, string text, bool red)
        {
            hud.GetComponent<MatchLifecycleHudView>().RenderClock(time);
            var clock = hud.GetComponentsInChildren<TMP_Text>(true).Single(t => t.name == "MatchClock");
            Assert.That(clock.text, Is.EqualTo(text));
            Assert.That(clock.color, Is.EqualTo(red ? PartyUiTheme.SoftCoral : PartyUiTheme.SurfaceHighlight));
            Assert.That(clock.transform.parent.GetComponents<Image>().Any(i => i.enabled), Is.False);
            Assert.That(clock.transform.parent.GetComponents<Outline>().Any(i => i.enabled), Is.False);
        }
        [TestCase(0,60)] [TestCase(1,60)] [TestCase(2,60)] [TestCase(3,60)] [TestCase(4,90)]
        public void SharedRoundDurations_AreSixtySecondsThenNinety(int stage, double expected)
        {
            var definition = MatchStageRules.ForStage(stage);
            Assert.That(definition.DurationSeconds, Is.EqualTo(expected));
            if (stage == 4) Assert.That(definition.Subtitle, Does.Contain("90 giây"));
        }
        [TestCase(60)] [TestCase(180)]
        public void Runtime_UsesOfficialDurationsAcrossAllFiveStages(double authoredDuration)
        {
            var runtime = new MatchSessionRuntime("parity", new GameplayConfiguration(matchDurationSeconds: authoredDuration, countdownDurationSeconds:0));
            Assert.That(runtime.AddParticipant("one",1,0,0), Is.True); Assert.That(runtime.AddParticipant("two",2,1,0), Is.True);
            runtime.LockRoster(0); runtime.BindSpawn(1,0); runtime.BindSpawn(2,0); runtime.Tick(0);
            var now = 0d;
            for (var i=0;i<5;i++)
            {
                Assert.That(runtime.StageIndex, Is.EqualTo(i));
                Assert.That(runtime.CurrentStageDurationSeconds, Is.EqualTo(i == 4 ? 90 : 60));
                now += runtime.CurrentStageDurationSeconds; runtime.Tick(now);
            }
            Assert.That(now, Is.EqualTo(330));
            Assert.That(runtime.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
        }
        [UnityTest] public IEnumerator ScoreboardAndResult_RenderSameOfflineStandingsAndActions()
        {
            var board = hud.GetComponentsInChildren<MatchStandingsTable>(true).Single(t => t.name=="ScoreboardPanel");
            board.Render(state);
            var card = board.transform.Find("StandingsCard");
            Assert.That(card.GetComponent<Image>().color, Is.EqualTo(PartyUiTheme.WarmCream));
            Assert.That(card.Find("StandingRow0/Cell1").GetComponent<TMP_Text>().text, Is.EqualTo("Player"));
            Assert.That(card.Find("StandingRow0/Cell2").GetComponent<TMP_Text>().text, Is.EqualTo("3"));
            Assert.That(card.Find("StandingRow1/Cell1").GetComponent<TMP_Text>().text, Is.EqualTo("Bot 1"));
            Assert.That(card.Find("StandingRow0").GetComponent<Image>().color, Is.EqualTo(PartyUiTheme.WarmNeutral));
            state.CurrentPhase = MatchLifecyclePhase.Ended; yield return null;
            var result=hud.GetComponent<MatchResultHudView>();
            Assert.That(result.IsVisible, Is.True); Assert.That(result.HeaderText, Is.EqualTo("VICTORY"));
            Assert.That(result.ReturnButton.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Play Again"));
            result.ReturnButton.onClick.Invoke(); Assert.That(state.Replayed, Is.True);
        }
        [TestCase("NetworkHUD")] [TestCase("OpponentHealthBar")]
        public void HealthWidgets_UseActualHealthAndGeometricPalette(string prefab)
        {
            var root = prefab=="NetworkHUD" ? hud : Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/UI/"+prefab+".prefab"));
            try
            {
                var health=root.GetComponentInChildren<NetworkHealthBarView>(true); health.gameObject.SetActive(true); health.EnsureStyle();
                var source=new HealthSample(); health.Bind(source);
                Assert.That(health.HealthText, Does.Contain("20/20"));
                Assert.That(health.HealthBar.value, Is.EqualTo(20));
                source.Change(6); Assert.That(health.HealthText, Does.Contain("6/20"));
                Assert.That(health.HealthBar.fillRect.GetComponent<Image>().color, Is.EqualTo(PartyUiTheme.SoftCoral));
                if(prefab=="NetworkHUD") Assert.That(hud.GetComponent<NetworkHealthHUD>().WeaponIcon, Is.Not.Null);
            }
            finally { if(root!=hud) Object.DestroyImmediate(root); }
        }
        [UnityTest] public IEnumerator KillFeed_HighlightsNamesAndRendersHistoryWithoutGuessingWeapon()
        {
            state.Entries.Add(new MatchKillFeedEntry{AttackerId="one",VictimId="two",AttackerSlot=0,VictimSlot=1,ServerTime=0});
            yield return new WaitForSecondsRealtime(.12f);
            var feed=hud.GetComponent<KillFeedHudView>();
            Assert.That(feed.FeedText, Does.Contain("<color=#FACC15><b>Player</b></color> eliminated <color=#FACC15><b>Bot 1</b></color>"));
            var container=hud.transform.Find("KillFeedRows");
            var containerImg=container.GetComponent<Image>();
            Assert.That(containerImg==null || containerImg.color.a==0f, Is.True);
            Assert.That(container.GetComponents<Outline>().Any(o => o.enabled), Is.False);
            var row=container.Find("FeedRow0"); Assert.That(row.gameObject.activeSelf, Is.True);
            var rowImg=row.GetComponent<Image>();
            Assert.That(rowImg==null || rowImg.color.a==0f, Is.True);
            Assert.That(row.GetComponents<Outline>().Any(o => o.enabled), Is.False);
            var entry=row.Find("Entry").GetComponent<TMP_Text>();
            Assert.That(entry.text, Does.StartWith("KO |"));
            Assert.That(entry.text, Does.Contain("<color=#FACC15><b>Player</b></color>"));
            Assert.That(entry.GetComponent<Shadow>(), Is.Not.Null);
            Assert.That(KillFeedHudView.HighlightName("</noparse><color=red>bad"), Does.Not.Contain("</noparse><color=red>"));
        }
        [Test] public void EscapeMenu_HasNoFooterAndKeepsSettings()
        {
            var menu=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/UI/InGameMenu.prefab"));
            try
            {
                var view=menu.GetComponent<InGameMenuView>(); view.SetSessionContext(RoomSessionMode.Lan,false);
                view.ShowPause(true); Canvas.ForceUpdateCanvases();
                Assert.That(view.SettingsButton, Is.Not.Null);
                foreach(var text in menu.GetComponentsInChildren<TMP_Text>(true))
                    Assert.That(text.text, Does.Not.Contain("dedicated room stays open"));
                var serialized=new SerializedObject(view); var hint=(TMP_Text)serialized.FindProperty("pauseHint").objectReferenceValue;
                Assert.That(hint.text, Is.Empty); Assert.That(hint.gameObject.activeSelf, Is.False);
                var card=(RectTransform)menu.transform.Find("PausePanel/MatchMenuCard");
                var header=(RectTransform)card.Find("PauseHeader");
                Assert.That(header, Is.Not.Null);
                var title=header.GetComponent<TMP_Text>();
                Assert.That(title.fontSize, Is.InRange(18f, 28f));
                Assert.That(title.enableAutoSizing, Is.False);
                Assert.That(title.color, Is.EqualTo(PartyUiTheme.DeepOcean));
                var cardCorners=new Vector3[4]; var headerCorners=new Vector3[4];
                card.GetWorldCorners(cardCorners); header.GetWorldCorners(headerCorners);
                Assert.That(headerCorners[0].x, Is.GreaterThanOrEqualTo(cardCorners[0].x - 0.5f));
                Assert.That(headerCorners[2].x, Is.LessThanOrEqualTo(cardCorners[2].x + 0.5f));
                Assert.That(headerCorners[0].y, Is.GreaterThanOrEqualTo(cardCorners[0].y - 0.5f));
                Assert.That(headerCorners[2].y, Is.LessThanOrEqualTo(cardCorners[2].y + 0.5f));
                Assert.That(title.GetPreferredValues(title.text).x, Is.LessThanOrEqualTo(header.rect.width));
            } finally { Object.DestroyImmediate(menu); }
        }
        [TestCase(1280,720)] [TestCase(1920,1080)]
        public void Standings_FitReferenceCanvasWithoutRowOrFooterOverlap(int width,int height)
        {
            var canvas=hud.GetComponent<Canvas>(); var scaler=hud.GetComponent<CanvasScaler>();
            Assert.That(canvas, Is.Not.Null); Assert.That(scaler.referenceResolution, Is.EqualTo(new Vector2(1920,1080)));
            foreach(var table in hud.GetComponentsInChildren<MatchStandingsTable>(true))
            {
                var card=(RectTransform)table.transform.Find("StandingsCard"); var scale=Mathf.Min(width/1920f,height/1080f);
                Assert.That(card.rect.width*scale, Is.LessThan(width)); Assert.That(card.rect.height*scale, Is.LessThan(height));
                for(var i=0;i<3;i++)
                { var a=(RectTransform)card.Find("StandingRow"+i); var b=(RectTransform)card.Find("StandingRow"+(i+1)); Assert.That(a.anchorMin.y, Is.GreaterThan(b.anchorMax.y)); }
            }
        }
        [Test] public void DedicatedPrefab_UsesSameSixtySecondStageBaseAsOffline()
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab");
            var controller=prefab.GetComponentsInChildren<MonoBehaviour>(true).Single(c=>c!=null && c.GetType().Name=="ServerMatchLifecycleController");
            var serialized=new SerializedObject(controller);
            Assert.That(serialized.FindProperty("matchDurationSeconds").doubleValue,Is.EqualTo(60));
            Assert.That(serialized.FindProperty("stageCount").intValue,Is.EqualTo(5));
        }
        private sealed class HealthSample:IHealthSource
        {
            public int CurrentHealth{get;private set;}=20; public int MaxHealth=>20;
            public event Action<int,int> OnHealthChanged;
            public void Change(int hp){CurrentHealth=hp;OnHealthChanged?.Invoke(hp,MaxHealth);}
        }
        private sealed class Sample:IMatchHudState
        {
            public MatchLifecyclePhase CurrentPhase=MatchLifecyclePhase.InProgress;
            public bool Replayed;
            public string SessionId=>"parity"; public MatchLifecyclePhase Phase=>CurrentPhase; public ulong StateRevision=>1;
            public int StageIndex=>0; public int StageCount=>5; public MatchStageDefinition CurrentStage=>MatchStageRules.ForStage(0);
            public string StageName=>CurrentStage.Name; public string StageSubtitle=>CurrentStage.Subtitle; public int ActiveIslandIndex=>0;
            public double DisplayClock=>60; public double CountdownRemaining=>0; public double PrepElapsedSeconds=>10; public double PostMatchRemaining=>10;
            public string WinnerParticipantId=>"one";
            public IReadOnlyList<MatchScoreEntry> Scores{get;}=new[]{new MatchScoreEntry{ParticipantId="one",SlotIndex=0,Rank=1,Kills=3,Deaths=1,IsConnected=true},new MatchScoreEntry{ParticipantId="two",SlotIndex=1,Rank=2,Kills=1,Deaths=3,IsConnected=true}};
            public List<MatchKillFeedEntry> Entries{get;}=new List<MatchKillFeedEntry>(); public IReadOnlyList<MatchKillFeedEntry> Feed=>Entries;
            public double FeedClockNow=>1; public bool IsOfflineMatch=>true; public bool IsLocalBound=>true; public string LocalParticipantId=>"one";
            public ParticipantLifeState LocalLifeState=>ParticipantLifeState.Alive; public double LocalRespawnRemainingSeconds=>0;
            public string DisplayNameFor(int slot)=>slot==0?"Player":"Bot "+slot;
            public void RequestReplay(){Replayed=true;}
        }
    }
}
#endif
