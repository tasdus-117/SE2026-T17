#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Networking;
using SmallArena.Server.Simulation;
using SmallArena.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object=UnityEngine.Object;
namespace SmallArena.Tests.PlayMode
{
    public sealed class M6UiParitySceneTests : UiInputTestFixture
    {
        public override void Setup()
        { base.Setup(); InputSystem.settings.updateMode=InputSettings.UpdateMode.ProcessEventsInDynamicUpdate; }
        [UnityTearDown] public IEnumerator Cleanup()
        {
            if(ClientAccountRuntime.Instance!=null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if(NetworkManager.singleton!=null) Object.Destroy(NetworkManager.singleton.gameObject);
            yield return null; NetworkManager.ResetStatics(); Transport.active=null;
            var scene=SceneManager.CreateScene("M6ParityCleanup"); SceneManager.SetActiveScene(scene);
            foreach(var loaded in Enumerable.Range(0,SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray())
                if(loaded!=scene) yield return SceneManager.UnloadSceneAsync(loaded);
        }
        [UnityTest] public IEnumerator Singleplayer_RealStartupBindsLocalHpBotBarsScoreboardAndFinalResult()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            ClientAccountRuntime.EnsureForMenu().Store.EnterGuestMode();
            Object.FindAnyObjectByType<MainMenuController>().OnSinglePlayerClicked();
            yield return null; yield return null; yield return null;
            var state=Object.FindAnyObjectByType<OfflineMatchCoordinator>();
            Assert.That(state,Is.Not.Null); Assert.That(state.Combatants.Count,Is.EqualTo(4));
            foreach(var actor in state.Combatants) if(actor.BotBrain!=null) actor.BotBrain.enabled=false;
            var hud=Object.FindAnyObjectByType<NetworkHealthHUD>();
            Assert.That(hud.IsVisible,Is.True); Assert.That(hud.HealthView.HealthText,Does.Contain("10/10"));
            Assert.That(hud.WeaponIcon.sprite,Is.Not.Null);
            Assert.That(Object.FindObjectsByType<NetworkHealthBarView>().Length,Is.GreaterThanOrEqualTo(4));
            var feedRows=hud.transform.Find("KillFeedRows");
            Assert.That(feedRows,Is.Not.Null);
            var row0Img=feedRows.Find("FeedRow0").GetComponent<UnityEngine.UI.Image>();
            Assert.That(row0Img==null || row0Img.color.a==0f,Is.True);
            var menuView=Object.FindAnyObjectByType<InGameMenuView>();
            Assert.That(menuView,Is.Not.Null);
            menuView.ShowPause(true); Canvas.ForceUpdateCanvases();
            var menuCard=(RectTransform)menuView.transform.Find("PausePanel/MatchMenuCard");
            var menuHeader=(RectTransform)menuCard.Find("PauseHeader");
            Assert.That(menuHeader,Is.Not.Null);
            var menuTitle=menuHeader.GetComponent<TMP_Text>();
            Assert.That(menuTitle.fontSize,Is.InRange(18f,28f));
            Assert.That(menuTitle.GetPreferredValues(menuTitle.text).x,Is.LessThanOrEqualTo(menuHeader.rect.width));
            menuView.ShowPause(false);
            var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Tab)); InputSystem.Update(); yield return null;
                Assert.That(hud.GetComponent<ScoreboardHudView>().IsVisible,Is.True);
                InputSystem.QueueStateEvent(keyboard,new KeyboardState()); InputSystem.Update(); yield return null;
                Assert.That(hud.GetComponent<ScoreboardHudView>().IsVisible,Is.False);
            } finally { InputSystem.RemoveDevice(keyboard); }
            for(var stage=0;stage<5;stage++)
            {
                state.AdvanceClockForTesting(10.1); yield return null;
                Assert.That(state.StageIndex,Is.EqualTo(stage)); Assert.That(state.Phase,Is.EqualTo(MatchLifecyclePhase.InProgress));
                Assert.That(state.DisplayClock,Is.InRange(stage==4?299d:179d,stage==4?300d:180d));
                state.AdvanceClockForTesting(stage==4?300:180); yield return null;
            }
            Assert.That(state.Phase,Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(hud.GetComponent<MatchResultHudView>().IsVisible,Is.True);
            Assert.That(hud.GetComponent<MatchResultHudView>().ReturnButton.GetComponentInChildren<TMP_Text>().text,Is.EqualTo("Play Again"));
        }
        // Keep the registered identity; Tutorial and Logout now both have a working action.
        [UnityTest] public IEnumerator MainMenu_ReplacesTutorialWithLogoutButtonInNavigationStack()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            var buttons=Object.FindObjectsByType<UnityEngine.UI.Button>(FindObjectsInactive.Include);
            var tutorial=buttons.Single(b=>b.name=="TutorialButton");
            Assert.That(tutorial.gameObject.activeInHierarchy,Is.True);
            Assert.That(tutorial.interactable,Is.True);
            Assert.That(tutorial.onClick.GetPersistentMethodName(0),Is.EqualTo("OnTutorialClicked"));
            var logout=buttons.Single(b=>b.name=="LogoutButton");
            var single=buttons.Single(b=>b.name=="SinglePlayerButton");
            Assert.That(logout.gameObject.activeInHierarchy,Is.True);
            Assert.That(logout.interactable,Is.True);
            Assert.That(logout.GetComponentInChildren<TMP_Text>(true).text,Is.EqualTo("Log out"));
            Assert.That(logout.onClick.GetPersistentEventCount(),Is.GreaterThan(0));
            Assert.That(logout.onClick.GetPersistentMethodName(0),Is.EqualTo("OnLogoutClicked"));
            var logoutRect=(RectTransform)logout.transform; var singleRect=(RectTransform)single.transform; var tutorialRect=(RectTransform)tutorial.transform;
            Assert.That(logoutRect.anchorMin.x,Is.EqualTo(singleRect.anchorMin.x).Within(0.01f));
            Assert.That(tutorialRect.anchorMax.y,Is.LessThan(singleRect.anchorMin.y));
            Assert.That(logoutRect.anchorMax.y,Is.LessThan(tutorialRect.anchorMin.y));
        }
    }
    public sealed class M6UiParityGraphicalTests
    {
        [UnityTearDown] public IEnumerator Cleanup()
        {
            if(ClientAccountRuntime.Instance!=null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if(NetworkManager.singleton!=null) Object.Destroy(NetworkManager.singleton.gameObject);
            yield return null; NetworkManager.ResetStatics(); Transport.active=null;
            var scene=SceneManager.CreateScene("M6ParityCleanup"); SceneManager.SetActiveScene(scene);
            foreach(var loaded in Enumerable.Range(0,SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray())
                if(loaded!=scene) yield return SceneManager.UnloadSceneAsync(loaded);
        }
        [UnityTest] public IEnumerator AuthCard_IsLeftAlignedWarmCreamAndHasAmberFocusAndCoralInvalidBorder()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu"); yield return null; yield return null;
            if(!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(Object.FindAnyObjectByType<UIDocument>(),Is.Null,"Headless CI must not create Account UIDocument visuals.");
                if(ClientAccountRuntime.Instance!=null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
                yield return null;
                yield break;
            }
            var view=Object.FindAnyObjectByType<ClientAccountView>(); Assert.That(view,Is.Not.Null);
            var root=view.GetComponent<UIDocument>().rootVisualElement;
            Assert.That(root.ClassListContains("auth-redesign"),Is.True);
            var expectedCreamPanel=new Color(1f,243f/255f,222f/255f,0.96f);
            var expectedDeepOcean=(Color)new Color32(37,61,96,255);
            var expectedAmberFocus=(Color)new Color32(246,196,83,255);
            var expectedCoralInvalid=(Color)new Color32(223,112,97,255);
            foreach(var size in new[]{new Vector2(1280,720),new Vector2(1920,1080)})
            {
                root.style.width=size.x; root.style.height=size.y; yield return null; yield return null;
                var panel=root.Q<ScrollView>("AuthPanel"); var card=root.Q("AccountCard");
                var title=root.Q<Label>(className:"account-brand");
                Assert.That(panel.resolvedStyle.backgroundColor.r,Is.EqualTo(expectedCreamPanel.r).Within(0.02f));
                Assert.That(panel.resolvedStyle.backgroundColor.g,Is.EqualTo(expectedCreamPanel.g).Within(0.02f));
                Assert.That(panel.resolvedStyle.backgroundColor.b,Is.EqualTo(expectedCreamPanel.b).Within(0.02f));
                Assert.That(panel.resolvedStyle.backgroundColor.a,Is.EqualTo(expectedCreamPanel.a).Within(0.02f));
                Assert.That(card.resolvedStyle.backgroundColor.a,Is.EqualTo(0f).Within(0.01f));
                Assert.That(title.resolvedStyle.color,Is.EqualTo(expectedDeepOcean));
                Assert.That(panel.worldBound.center.x,Is.LessThan(root.worldBound.center.x));
                Assert.That(panel.worldBound.xMin,Is.GreaterThanOrEqualTo(root.worldBound.xMin));
                Assert.That(panel.worldBound.yMax,Is.LessThanOrEqualTo(root.worldBound.yMax));
                var guest=root.Q<UnityEngine.UIElements.Button>("AuthGuest");
                Assert.That(guest.worldBound.height,Is.GreaterThan(45f));
                if(size.y>=1000f) Assert.That(guest.worldBound.yMax,Is.LessThanOrEqualTo(panel.contentViewport.worldBound.yMax + 2f));
                var field=root.Q<TextField>("AuthUsername"); field.value="valid_user"; field.Focus(); yield return null; yield return null;
                var input=field.Q(className:"unity-text-field__input");
                Assert.That(input.resolvedStyle.borderTopColor,Is.EqualTo(expectedAmberFocus));
                field.AddToClassList("invalid"); yield return null; yield return null;
                Assert.That(input.resolvedStyle.borderTopColor,Is.EqualTo(expectedCoralInvalid));
                field.RemoveFromClassList("invalid");
            }
            if(ClientAccountRuntime.Instance!=null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            yield return null;
        }
        [UnityTest] public IEnumerator MainMenu_LogoutClearsSessionAndNavigatesToAuthMenu()
        {
            var runtime=ClientAccountRuntime.EnsureForMenu();
            runtime.Store.EnterGuestMode();
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null; yield return null;
            var logout=Object.FindObjectsByType<UnityEngine.UI.Button>(FindObjectsInactive.Include).Single(b=>b.name=="LogoutButton");
            Assert.That(logout.GetComponentInChildren<TMP_Text>(true).text,Is.EqualTo("Log out"));
            var tutorial=Object.FindObjectsByType<UnityEngine.UI.Button>(FindObjectsInactive.Include).Single(b=>b.name=="TutorialButton");
            Assert.That(tutorial.interactable,Is.True);
            if(!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(logout.onClick.GetPersistentMethodName(0),Is.EqualTo("OnLogoutClicked"));
                runtime.Store.Clear();
                Assert.That(runtime.Store.IsGuestMode,Is.False);
                Assert.That(runtime.Store.IsAuthenticated,Is.False);
                Assert.That(runtime.Store.Current,Is.Null);
                if(ClientAccountRuntime.Instance!=null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
                yield return null;
                yield break;
            }
            logout.onClick.Invoke();
            ConfirmDialogView.Active.ConfirmButton.onClick.Invoke();
            var deadline=Time.realtimeSinceStartup+5f;
            while(SceneManager.GetActiveScene().name!="AuthMenu" && Time.realtimeSinceStartup<deadline) yield return null;
            Assert.That(runtime.Store.IsGuestMode,Is.False);
            Assert.That(runtime.Store.IsAuthenticated,Is.False);
            Assert.That(runtime.Store.Current,Is.Null);
            Assert.That(SceneManager.GetActiveScene().name,Is.EqualTo("AuthMenu"));
            if(ClientAccountRuntime.Instance!=null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            yield return null;
        }
    }
}
#endif
