using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BSTestRunner
{
    internal sealed partial class Selection1408
    {
        // Keep the installed mod set intact; rely on native AutoPlay submission protection.
        // Initial validation still requires a network-isolated test profile.
        public void CheckPlaySmokeEnvironment()
        {
            bool flag = false;
            foreach (string arg in Environment.GetCommandLineArgs())
                if (arg == "--auto_play") flag = true;
            if (!flag) throw new InvalidOperationException("Playback requires the game's --auto_play launch argument.");
            var rankingClients = new List<string>();
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string? name = a.GetName().Name;
                if (name == "ScoreSaber" || name == "BeatLeader" || name == "AccSaber")
                    rankingClients.Add(name + " (" + a.ManifestModule.ModuleVersionId + ")");
            }
            rankingClients.Sort(StringComparer.Ordinal);
            // Require the exact locally inspected protection providers, not an absent ranking client.
            _ = ExactAssembly("SongCore", _is1441 ? "0f52c16b-1f76-4cce-b2bf-8ecd98103b91" : "66371e0c-a174-4410-bec7-a6034e74772f");
            _ = ExactAssembly("SiraUtil", _is1441 ? "92247394-d2b1-4bcb-ae81-93e3f821acfb" : "d6e0b844-1bfd-494f-afd1-0e9d58e1553d");
            _ = ExactAssembly("BGLib.AppFlow", _is1441 ? "03eeeeb2-b56b-4336-b941-20fdad3611f3" : "4f6fb029-28f6-4678-a799-a574c7d0ce84");
            _ = ExactAssembly("GameplayCore", _is1441 ? "25fd3808-cf66-403c-b7f2-26ad55270864" : "dca50899-aeee-42f7-8a74-f979aab91b2c");
            _journal.Event("play-smoke-preflight", "--auto_play present; ranking clients: " +
                (rankingClients.Count == 0 ? "none" : string.Join(", ", rankingClients)) +
                "; native protection expected; network isolation is operator responsibility");
        }

        private object? _requestedTransition;
        private bool _standardGameplayVerified;

        public IEnumerator PlaySmoke()
        {
            var songs = _scenario.Songs!;
            int start = _scenario.SelectSongIndex;
            int endExclusive = _scenario.IsPlaylist ? songs.Length : start + 1;
            int completed = 0;
            int index = start;
            bool endurance = _scenario.EnduranceSeconds > 0;
            if (endurance)
                _journal.Event("endurance-start", "target_seconds=" + _scenario.EnduranceSeconds);
            double enduranceStart = _journal.ElapsedSeconds;
            while (true)
            {
                if (completed != 0)
                {
                    // Continue must have returned to the current Solo selection, not the root menu.
                    _journal.Event("between-songs-wait-start", "seconds=" + _scenario.BetweenSongsWaitSeconds);
                    double waitEnd = _journal.ElapsedSeconds + _scenario.BetweenSongsWaitSeconds;
                    while (_journal.ElapsedSeconds < waitEnd)
                    {
                        CheckMenu(double.MaxValue, "between songs wait");
                        if (!SelectionReadyAfterResults()) throw new InvalidOperationException("Selection changed between songs.");
                        yield return _poll;
                    }
                    CheckMenu(double.MaxValue, "next song selection");
                    if (!SelectionReadyAfterResults()) throw new InvalidOperationException("Selection not ready for next song.");
                    _journal.Event("between-songs-wait-complete");
                    double deadline = Deadline();
                    while (!Bool(_loader, null, "AreSongsLoaded", Static) || Bool(_loader, null, "AreSongsLoading", Static))
                    {
                        CheckMenu(deadline, "SongCore readiness before next song");
                        yield return _poll;
                    }
                    object solo = FindUniqueReadySolo() ?? throw new InvalidOperationException("No ready Solo for next song.");
                    var selection = SelectSong(solo, index);
                    try { while (selection.MoveNext()) yield return selection.Current; }
                    finally { (selection as IDisposable)?.Dispose(); }
                    selection = null!;
                    // Do not retain menu controllers across the next gameplay scene.
                    solo = null!;
                }
                _journal.Event("song-start", "index=" + index + "; " + Describe(songs[index]));
                var play = PlayOne(songs[index]);
                try { while (play.MoveNext()) yield return play.Current; }
                finally { (play as IDisposable)?.Dispose(); }
                play = null!;
                _journal.Event("song-completed", "index=" + index + "; " + Describe(songs[index]));
                completed++;
                if (endurance)
                {
                    // Never cut a song short to satisfy the duration target. Stop only after
                    // its verified result and return to Solo, before selecting another song.
                    double elapsed = _journal.ElapsedSeconds - enduranceStart;
                    if (elapsed >= _scenario.EnduranceSeconds)
                    {
                        _journal.Event("endurance-complete", "songsCompleted=" + completed +
                            "; target_seconds=" + _scenario.EnduranceSeconds);
                        break;
                    }
                    index = (index + 1) % songs.Length;
                }
                else if (++index >= endExclusive) break;
            }
            _journal.Event("shutdown-wait-start", "seconds=" + _scenario.ShutdownWaitSeconds);
            double end = _journal.ElapsedSeconds + _scenario.ShutdownWaitSeconds;
            while (_journal.ElapsedSeconds < end)
            {
                if (SceneManager.GetActiveScene().name != "MainMenu") throw new InvalidOperationException("Left MainMenu during shutdown wait.");
                yield return _poll;
            }
            if (SceneManager.GetActiveScene().name != "MainMenu") throw new InvalidOperationException("Left MainMenu during shutdown wait.");
            _journal.Event("shutdown-wait-complete");
            _journal.Finish("completed", (endurance ? "Endurance" : "Playback smoke") + "; songsCompleted=" + completed + "; not a benchmark.");
            if (_scenario.QuitOnComplete) Application.Quit();
        }

        private IEnumerator PlayOne(SongSpec song)
        {
            RequestPlay(song);
            double deadline = Deadline();
            while (SceneManager.GetActiveScene().name != "GameCore")
            {
                if (_journal.ElapsedSeconds >= deadline) throw new TimeoutException("GameCore did not become active after Play.");
                yield return _poll;
            }
            _journal.Event("gamecore-active", Describe(song));
            // Subscribe before the intro ends; a late attachment is a failed test,
            // not an excuse to substitute a guessed start timestamp.
            using (var timing = new GameplayTiming1408(_mainFlow.Assembly, _journal))
            {
                deadline = Deadline();
                while (!timing.TryAttach())
                {
                    if (SceneManager.GetActiveScene().name != "GameCore" || _journal.ElapsedSeconds >= deadline)
                        throw new InvalidOperationException("Could not attach gameplay timing before level start.");
                    yield return _poll;
                }
                deadline = Deadline();
                while (!VerifyPlaybackIfReady(song))
                {
                    if (SceneManager.GetActiveScene().name != "GameCore") throw new InvalidOperationException("Left GameCore before playback verification.");
                    if (_journal.ElapsedSeconds >= deadline) throw new TimeoutException("Gameplay transition did not finish.");
                    yield return _poll;
                }
                _journal.Event("autoplay-verified", "RecPlayBehaviour.State.playback=true; recording=false");
                // Only the existing coarse scene poll during play. Native timing callbacks
                // record ticks in memory; no reflection, logging or I/O in the callbacks.
                deadline = _journal.ElapsedSeconds + _scenario.PlayTimeoutSeconds;
                while (SceneManager.GetActiveScene().name != "MainMenu")
                {
                    if (_journal.ElapsedSeconds >= deadline) throw new TimeoutException("Gameplay did not return to MainMenu.");
                    yield return _poll;
                }
                _journal.Event("gameplay-returned-to-menu");
                timing.WriteVerifiedWindow(Describe(song));
            }
            deadline = Deadline();
            while (!VerifyResultsAndContinueIfReady(song))
            {
                CheckMenu(deadline, "results readiness");
                yield return _poll;
            }
            deadline = Deadline();
            while (!SelectionReadyAfterResults())
            {
                CheckMenu(deadline, "return to song selection");
                yield return _poll;
            }
            _journal.Event("song-selection-returned");
        }

        private void RequestPlay(SongSpec song)
        {
            CheckMenu(double.MaxValue, "Play preflight");
            CheckPlaySmokeEnvironment(); // Recheck after menu readiness, before launching.
            // The parent main flow need not be active while Solo owns the menu.
            // Use the exact coordinator whose selection was just verified.
            object solo = _verifiedSolo ?? throw new InvalidOperationException("No verified Solo flow before Play.");
            _verifiedSolo = null;
            if (!ReferenceEquals(FindUniqueReadySolo(), solo))
                throw new InvalidOperationException("Verified Solo flow is no longer the unique ready Solo flow.");
            object nav = RequiredField(_selectionFlow, solo, "levelSelectionNavigationController");
            object collection = RequiredField(_nav, nav, "_levelCollectionNavigationController");
            object detailController = RequiredField(_collection, collection, "_levelDetailViewController");
            object detail = RequiredField(_detailController, detailController, "_standardLevelDetailView");
            if (!ReadyFlow(solo) || !ReadyView(detailController) || !PlayReady(detail) ||
                !KeyMatches(Prop(_detail, detail, "beatmapKey"), song) || !KeyMatches(Prop(_nav, nav, "beatmapKey"), song))
                throw new InvalidOperationException("Exact Play preconditions changed after selection.");
            object button = Prop(_detail, detail, "actionButton") ?? throw new InvalidOperationException("Missing Play button.");
            object click = Prop(button.GetType(), button, "onClick") ?? throw new InvalidOperationException("Missing Play button event.");
            // The ordinary button event preserves game/mod listeners. Verify UnityEvent signature at runtime.
            var invoke = click.GetType().GetMethod("Invoke", Public, null, Type.EmptyTypes, null);
            if (invoke == null || invoke.ReturnType != typeof(void)) throw new MissingMethodException("Play button event Invoke()");
            // Read the actual standard transition data after the game initializes it.
            // Keep this reference only until gameplay preflight has completed.
            var singlePlayer = TypeOf(_mainFlow.Assembly, "SinglePlayerLevelSelectionFlowCoordinator");
            var transitions = TypeOf(_mainFlow.Assembly, "MenuTransitionsHelper");
            object helper = RequiredField(singlePlayer, solo, "_menuTransitionsHelper");
            _requestedTransition = RequiredField(transitions, helper, "_standardLevelScenesTransitionSetupData");
            _standardGameplayVerified = false;
            _journal.Event("play-requested", Describe(song));
            invoke.Invoke(click, null);
        }

        private Object? FindUniqueReadySolo()
        {
            Object? found = null;
            foreach (Object obj in Object.FindObjectsOfType(_solo))
            {
                if (!ReadyFlow(obj) || Child(obj) != null) continue;
                if (found != null) throw new InvalidOperationException("Multiple ready Solo flows.");
                found = obj;
            }
            return found;
        }

        private bool VerifyPlaybackIfReady(SongSpec song)
        {
            var appFlow = ExactAssembly("BGLib.AppFlow", _is1441 ? "03eeeeb2-b56b-4336-b941-20fdad3611f3" : "4f6fb029-28f6-4678-a799-a574c7d0ce84");
            Type scenesType = TypeOf(appFlow, "GameScenesManager");
            Object? manager = null;
            foreach (Object obj in Object.FindObjectsOfType(scenesType))
            {
                if (manager != null) throw new InvalidOperationException("Multiple GameScenesManagers.");
                manager = obj;
            }
            if (manager == null || Bool(scenesType, manager, "isInTransition", Public)) return false;
            object? container = Prop(scenesType, manager, "currentScenesContainer");
            if (container == null) return false;
            Type stateType = TypeOf(_mainFlow.Assembly, "RecPlayBehaviour+State");
            // Exact Resolve(Type) is checked at runtime: this Zenject overload was not in the report.
            object state = Invoke(container.GetType(), container, "Resolve", Public, new[] { typeof(Type) }, stateType)
                ?? throw new InvalidOperationException("Missing gameplay playback state.");
            const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            if (!stateType.IsInstanceOfType(state) || !(Field(stateType, state, "playback", fields) is bool playback) || !playback ||
                !(Field(stateType, state, "recording", fields) is bool recording) || recording)
                throw new InvalidOperationException("Unexpected gameplay playback/recording state.");
            // GameplayCoreInstaller binds the actual BeatmapKey in this container.
            object? actualKey = Invoke(container.GetType(), container, "Resolve", Public, new[] { typeof(Type) }, _key);
            var transitionType = TypeOf(_mainFlow.Assembly, "StandardLevelScenesTransitionSetupDataSO");
            object transition = _requestedTransition ?? throw new InvalidOperationException("Missing requested standard transition.");
            _requestedTransition = null;
            object? transitionKey = Prop(transitionType, transition, "beatmapKey");
            bool practice = Prop(transitionType, transition, "practiceSettings") != null;
            string? mode = Convert.ToString(Prop(transitionType, transition, "gameMode"));
            _journal.Event("gameplay-key-observed", "actual=" + DescribeKey(actualKey) +
                "; transition=" + DescribeKey(transitionKey) + "; practiceSettingsPresent=" + practice + "; gameMode=" + mode);
            if (!KeyMatches(actualKey, song) || !KeyMatches(transitionKey, song) || practice || mode != "Solo")
                throw new InvalidOperationException("Expected exact standard Solo gameplay without practice settings.");
            _standardGameplayVerified = true;
            return true;
        }

        private bool VerifyResultsAndContinueIfReady(SongSpec song)
        {
            Object? solo = FindUniqueReadySolo();
            if (solo == null) return false;
            Type resultsType = TypeOf(_mainFlow.Assembly, "ResultsViewController");
            object? results = Field(_solo, solo, "_resultsViewController");
            if (!ReadyView(results) || !ReferenceEquals(Prop(_flow, solo, "topViewController"), results)) return false;
            object button = RequiredField(resultsType, results, "_continueButton");
            if (!(button is Behaviour b) || b == null || !b.isActiveAndEnabled || !Bool(button.GetType(), button, "interactable", Public))
                return false;
            object? resultKey = Field(resultsType, results, "_beatmapKey");
            bool resultPractice = Bool(resultsType, results, "practice", Public);
            _journal.Event("results-key-observed", "actual=" + DescribeKey(resultKey) +
                "; expected=" + Describe(song) + "; resultPractice=" + resultPractice +
                "; standardGameplayVerified=" + _standardGameplayVerified);
            var core = ExactAssembly("GameplayCore", _is1441 ? "25fd3808-cf66-403c-b7f2-26ad55270864" : "dca50899-aeee-42f7-8a74-f979aab91b2c");
            Type completionType = TypeOf(core, "LevelCompletionResults");
            object completion = RequiredField(resultsType, results, "_levelCompletionResults");
            string? endState = Convert.ToString(Field(completionType, completion, "levelEndStateType", Public));
            bool invalidated = (bool)Field(completionType, completion, "invalidated", Public)!;
            var sira = ExactAssembly("SiraUtil", _is1441 ? "92247394-d2b1-4bcb-ae81-93e3f821acfb" : "d6e0b844-1bfd-494f-afd1-0e9d58e1553d");
            Type ext = TypeOf(sira, "SiraUtil.Extras.Extensions");
            bool enabled = (bool)Invoke(ext, null, "ScoreSubmissionEnabled", Static, new[] { completionType }, completion)!;
            string? endAction = Convert.ToString(Field(completionType, completion, "levelEndAction", Public));
            _journal.Event("results-observed", Describe(song) + "; endState=" + endState + "; endAction=" + endAction +
                "; invalidated=" + invalidated + "; siraScoreSubmissionEnabled=" + enabled);
            if (!KeyMatches(resultKey, song))
                throw new InvalidOperationException("Wrong results beatmap key: " + DescribeKey(resultKey));
            // The result view's practice presentation flag is not proof that the song ran in Practice.
            // Only accept it after independently verifying the actual standard gameplay transition.
            if (!_standardGameplayVerified || endState != "Cleared" || endAction != "None" || enabled)
                throw new InvalidOperationException("Expected verified standard gameplay and cleared, non-submittable result. Inspect before continuing.");
            _journal.Event("results-verified", Describe(song) + "; resultPractice=" + resultPractice +
                "; endState=" + endState + "; invalidated=" + invalidated + "; siraScoreSubmissionEnabled=" + enabled);
            _journal.Event("continue-requested");
            Invoke(resultsType, results, "ContinueButtonPressed", Private, Type.EmptyTypes);
            return true;
        }

        private string DescribeKey(object? key)
        {
            if (key == null) return "<null>";
            return "levelId=" + Convert.ToString(Field(_key, key, "levelId", Public)) +
                "; characteristic=" + (CharacteristicName(Field(_key, key, "beatmapCharacteristic", Public)) ?? "<null>") +
                "; difficulty=" + Convert.ToString(Field(_key, key, "difficulty", Public));
        }

        private bool SelectionReadyAfterResults()
        {
            Object? solo = FindUniqueReadySolo();
            if (solo == null) return false;
            object results = RequiredField(_solo, solo, "_resultsViewController");
            if (Bool(_view, results, "isActivated", Public)) return false;
            object nav = RequiredField(_selectionFlow, solo, "levelSelectionNavigationController");
            object collection = RequiredField(_nav, nav, "_levelCollectionNavigationController");
            object listView = RequiredField(_collection, collection, "_levelCollectionViewController");
            return ReadyView(listView);
        }
    }
}
