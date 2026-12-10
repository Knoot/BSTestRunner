using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BSTestRunner
{
    internal sealed class StartupRunner : MonoBehaviour
    {
        private bool _leftMenu;
        private bool _watchingMenu;

        public void Begin(Scenario scenario, RunJournal journal)
        {
            StartCoroutine(GuardedRun(scenario, journal));
        }

        private IEnumerator GuardedRun(Scenario scenario, RunJournal journal)
        {
            var steps = Run(scenario, journal);
            try
            {
                while (true)
                {
                    object? current = null;
                    bool more = false;
                    Exception? failure = null;
                    try
                    {
                        more = steps.MoveNext();
                        if (more) current = steps.Current;
                    }
                    catch (Exception ex) { failure = ex; }
                    if (failure != null)
                    {
                        Plugin.Log?.Error("BSTestRunner failed: " + failure);
                        try { journal.Finish("failed", failure.ToString()); }
                        catch (Exception ex) { Plugin.Log?.Error("BSTestRunner journal failure: " + ex); }
                        break; // Failure leaves the game running for inspection.
                    }
                    if (!more) break;
                    yield return current;
                }
            }
            finally
            {
                (steps as IDisposable)?.Dispose();
                StopWatchingMenu();
            }
        }

        private IEnumerator Run(Scenario scenario, RunJournal journal)
        {
            journal.Event("waiting-for-main-menu");
            double deadline = journal.ElapsedSeconds + scenario.MenuTimeoutSeconds;
            while (SceneManager.GetActiveScene().name != "MainMenu")
            {
                if (journal.ElapsedSeconds >= deadline)
                    throw new TimeoutException("MainMenu did not become the active scene.");
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (scenario.IsSelection)
            {
                // Flatten the iterator so GuardedRun observes exceptions from every step.
                var adapter = new Selection1408(scenario, journal);
                if (scenario.IsPlaySmoke) adapter.CheckPlaySmokeEnvironment();
                var selection = adapter.Run();
                try
                {
                    while (selection.MoveNext()) yield return selection.Current;
                }
                finally { (selection as IDisposable)?.Dispose(); }
                // Drop the selection iterator (and its menu/level references) before gameplay.
                selection = null!;
                if (scenario.IsPlaySmoke)
                {
                    var play = adapter.PlaySmoke();
                    try { while (play.MoveNext()) yield return play.Current; }
                    finally { (play as IDisposable)?.Dispose(); }
                }
                yield break;
            }
            // MainMenu active is the deliberately limited readiness criterion of TR-0001.
            // It is not proof that SongCore or the menu UI have finished loading.
            journal.Event("main-menu-active");
            _leftMenu = false;
            _watchingMenu = true;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            journal.Event("startup-wait-start", "seconds=" + scenario.StartupWaitSeconds);
            double end = journal.ElapsedSeconds + scenario.StartupWaitSeconds;
            while (journal.ElapsedSeconds < end)
            {
                if (_leftMenu) throw new InvalidOperationException("MainMenu left during startup wait.");
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (_leftMenu || SceneManager.GetActiveScene().name != "MainMenu")
                throw new InvalidOperationException("MainMenu left during startup wait.");
            StopWatchingMenu();
            journal.Event("startup-wait-complete");
            journal.Finish("completed");
            if (scenario.QuitOnComplete) Application.Quit();
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            if (next.name != "MainMenu") _leftMenu = true;
        }

        private void StopWatchingMenu()
        {
            if (!_watchingMenu) return;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            _watchingMenu = false;
        }

        private void OnDestroy() => StopWatchingMenu();
    }
}
