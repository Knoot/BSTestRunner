using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BSTestRunner
{
    // A small menu-only adapter for the exact binaries inspected by ApiProbe.
    // No assembly-wide type/method discovery, no Harmony, no game API reference in the startup scenario.
    internal sealed partial class Selection1408
    {
        private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.Static;
        private readonly Scenario _scenario;
        private object? _verifiedSolo;
        private readonly RunJournal _journal;
        private readonly Type _mainFlow, _mainMenu, _solo, _selectionFlow, _nav, _filter, _collection;
        private readonly Type _category, _detailController, _detail, _table, _collectionView, _search;
        private readonly Type _difficultyController, _characteristicController, _level, _characteristic, _key;
        private readonly Type _loader, _flow, _view;
        private readonly WaitForSecondsRealtime _poll = new WaitForSecondsRealtime(0.25f);

        public Selection1408(Scenario scenario, RunJournal journal)
        {
            _scenario = scenario; _journal = journal;
            string version = Application.version;
            bool is1441 = version == "1.44.1" || version.StartsWith("1.44.1_", StringComparison.Ordinal);
            bool is1408 = version == "1.40.8" || version.StartsWith("1.40.8_", StringComparison.Ordinal);
            if (!is1408 && !is1441) throw new InvalidOperationException("Unsupported selection version: " + version);
            if (is1441 && scenario.IsPlayback) throw new InvalidOperationException("Playback is not yet supported on 1.44.1.");
            // The probed menu signatures match; retain a separate exact binary identity set per version.
            var main = ExactAssembly("Main", is1441 ? "e87bc217-74e4-4b9c-ac2f-7be831f50823" : "3ace1df4-b4db-4a17-8cbb-e245b3cb2bd5");
            var data = ExactAssembly("DataModels", is1441 ? "d60bab9d-5ff1-4804-9425-fc466aaa2c8b" : "cc87092e-551a-4a63-8da0-701ba7a2d080");
            var beatmap = ExactAssembly("BeatmapCore", is1441 ? "4a31df13-d739-4107-8df0-0da85d3277eb" : "26e5c282-93e2-4b32-ad9a-7bfb525ed789");
            var view = ExactAssembly("BeatSaber.ViewSystem", is1441 ? "dfb05af8-bad6-4162-95a7-e1148ac288d7" : "370ed1c5-18ed-4bb2-9885-8a9f2d8e0943");
            var songCore = ExactAssembly("SongCore", is1441 ? "0f52c16b-1f76-4cce-b2bf-8ecd98103b91" : "66371e0c-a174-4410-bec7-a6034e74772f");
            _journal.Event("selection-api-verified", "game=" + version + "; five assembly MVIDs matched");
            _mainFlow = TypeOf(main, "MainFlowCoordinator"); _mainMenu = TypeOf(main, "MainMenuViewController");
            _solo = TypeOf(main, "SoloFreePlayFlowCoordinator"); _selectionFlow = TypeOf(main, "LevelSelectionFlowCoordinator");
            _nav = TypeOf(main, "LevelSelectionNavigationController"); _filter = TypeOf(main, "LevelFilteringNavigationController");
            _collection = TypeOf(main, "LevelCollectionNavigationController"); _category = TypeOf(main, "SelectLevelCategoryViewController");
            _detailController = TypeOf(main, "StandardLevelDetailViewController"); _detail = TypeOf(main, "StandardLevelDetailView");
            _table = TypeOf(main, "LevelCollectionTableView"); _collectionView = TypeOf(main, "LevelCollectionViewController");
            _search = TypeOf(main, "LevelSearchViewController");
            _difficultyController = TypeOf(main, "BeatmapDifficultySegmentedControlController");
            _characteristicController = TypeOf(main, "BeatmapCharacteristicSegmentedControlController");
            _level = TypeOf(data, "BeatmapLevel"); _key = TypeOf(data, "BeatmapKey");
            _characteristic = TypeOf(data, "BeatmapCharacteristicSO");
            _ = TypeOf(beatmap, "BeatmapDifficulty");
            _loader = TypeOf(songCore, "SongCore.Loader"); _flow = TypeOf(view, "HMUI.FlowCoordinator"); _view = TypeOf(view, "HMUI.ViewController");
        }

        public IEnumerator Run()
        {
            _journal.Event("waiting-for-menu-and-songcore");
            double deadline = Deadline();
            Object? main = null;
            object? menu = null;
            // Wait for the actual main-menu view, not just the active Unity scene.
            while (true)
            {
                CheckMenu(deadline, "initial menu readiness");
                if (Bool(_loader, null, "AreSongsLoaded", Static) && !Bool(_loader, null, "AreSongsLoading", Static))
                {
                    main = FindUniqueActiveMain();
                    if (main != null)
                    {
                        menu = Field(_mainFlow, main, "_mainMenuViewController");
                        if (ReadyView(menu) && Child(main) == null) break;
                    }
                }
                yield return _poll;
            }
            _journal.Event("menu-and-songcore-ready");
            // Resolve every requested entry before any navigation. Never substitute another level/difficulty.
            var songs = _scenario.Songs!;
            for (int i = 0; i < songs.Length; i++)
            {
                _ = Resolve(songs[i]);
                _journal.Event("song-resolved", "index=" + i + "; " + Describe(songs[i]));
            }
            _journal.Event("startup-wait-start", "seconds=" + _scenario.StartupWaitSeconds);
            double end = _journal.ElapsedSeconds + _scenario.StartupWaitSeconds;
            while (_journal.ElapsedSeconds < end)
            {
                EnsureRoot(main!, menu!);
                yield return _poll;
            }
            EnsureRoot(main!, menu!);
            _journal.Event("startup-wait-complete");
            // Call the actual menu handler, not an independent scene transition.
            var menuButton = TypeOf(_mainMenu.Assembly, "MainMenuViewController+MenuButton");
            Invoke(_mainMenu, menu!, "HandleMenuButton", Private, new[] { menuButton }, Enum.Parse(menuButton, "SoloFreePlay"));
            _journal.Event("solo-menu-requested");
            object solo = RequiredField(_mainFlow, main!, "_soloFreePlayFlowCoordinator");
            deadline = Deadline();
            while (!ReferenceEquals(Child(main!), solo) || !ReadyFlow(solo))
            {
                CheckMenu(deadline, "Solo flow activation"); yield return _poll;
            }
            if (!_solo.IsInstanceOfType(solo)) throw new InvalidOperationException("Unexpected Solo coordinator.");
            _journal.Event("solo-menu-ready");
            var selection = SelectSong(solo, _scenario.SelectSongIndex, main);
            try { while (selection.MoveNext()) yield return selection.Current; }
            finally { (selection as IDisposable)?.Dispose(); }
        }

        // Reacquire menu controllers for every selection; never reuse a previous scene's views.
        private IEnumerator SelectSong(object solo, int index, object? main = null)
        {
            SongSpec song = _scenario.Songs![index];
            object level = Resolve(song);
            EnsureSolo(main, solo);
            object nav = RequiredField(_selectionFlow, solo, "levelSelectionNavigationController");
            object filter = RequiredField(_nav, nav, "_levelFilteringNavigationController");
            object collection = RequiredField(_nav, nav, "_levelCollectionNavigationController");
            object category = RequiredField(_filter, filter, "_selectLevelCategoryViewController");
            object search = RequiredField(_filter, filter, "_levelSearchViewController");
            object listView = RequiredField(_collection, collection, "_levelCollectionViewController");
            object table = RequiredField(_collectionView, listView, "_levelCollectionTableView");
            object detailController = RequiredField(_collection, collection, "_levelDetailViewController");
            object detail = RequiredField(_detailController, detailController, "_standardLevelDetailView");
            double deadline = Deadline();
            while (!ReadyView(category) || !ReadyFlow(solo))
            {
                CheckMenu(deadline, "level collection readiness"); EnsureSolo(main, solo); yield return _poll;
            }
            EnsureSolo(main, solo);
            // Select All only if the target is not already in the current list. The actual category index is read, not hard-coded.
            if (!ReadyView(listView) || !TableContains(table, level))
            {
                if (Convert.ToString(Prop(_category, category, "selectedLevelCategory")) != "All")
                    SelectCategory(category, "All");
                Invoke(_search, search, "ResetFilter", Public, new[] { typeof(bool) }, false);
                _journal.Event("all-songs-requested");
            }
            deadline = Deadline();
            while (!ReadyFlow(solo) || !ReadyView(listView) || !TableContains(table, level))
            {
                CheckMenu(deadline, "requested level to appear in list"); EnsureSolo(main, solo); yield return _poll;
            }
            EnsureSolo(main, solo);
            using var contentGuard = new SelectionContentGuard(_detailController, detailController);
            double selectionDeadline = Math.Min(Deadline(), _journal.ElapsedSeconds + 10);
            Invoke(_collection, collection, "SelectLevel", Public, new[] { _level }, level);
            _journal.Event("song-selection-requested", Describe(song));
            deadline = selectionDeadline;
            while (!ReadyView(detailController) || !SameLevel(Prop(_detailController, detailController, "beatmapLevel"), level))
            {
                contentGuard.Check(); CheckMenu(deadline, "level detail selection"); EnsureSolo(main, solo); yield return _poll;
            }
            // UI controllers are populated asynchronously. Wait for the actual requested option to be available.
            object charController = RequiredField(_detail, detail, "_beatmapCharacteristicSegmentedControlController");
            object diffController = RequiredField(_detail, detail, "_beatmapDifficultySegmentedControlController");
            if (CharacteristicName(Prop(_characteristicController, charController, "selectedBeatmapCharacteristic")) != song.Characteristic)
            {
                deadline = selectionDeadline;
                int idx;
                while ((idx = IndexOf(Field(_characteristicController, charController, "_currentlyAvailableBeatmapCharacteristics"), x => CharacteristicName(x) == song.Characteristic)) < 0)
                {
                    contentGuard.Check(); CheckMenu(deadline, "characteristic option"); EnsureSolo(main, solo); yield return _poll;
                }
                SelectSegment(_characteristicController, charController, "_segmentedControl", "HandleBeatmapCharacteristicSegmentedControlDidSelectCell", idx,
                    () => CharacteristicName(Prop(_characteristicController, charController, "selectedBeatmapCharacteristic")) == song.Characteristic);
                _journal.Event("characteristic-selection-requested", song.Characteristic);
            }
            deadline = selectionDeadline;
            while (CharacteristicName(Prop(_characteristicController, charController, "selectedBeatmapCharacteristic")) != song.Characteristic)
            {
                contentGuard.Check(); CheckMenu(deadline, "selected characteristic"); EnsureSolo(main, solo); yield return _poll;
            }
            if (Convert.ToString(Prop(_difficultyController, diffController, "selectedDifficulty")) != song.Difficulty)
            {
                deadline = selectionDeadline;
                int idx;
                while ((idx = IndexOf(Field(_difficultyController, diffController, "_difficulties"), x => Convert.ToString(x) == song.Difficulty)) < 0)
                {
                    contentGuard.Check(); CheckMenu(deadline, "difficulty option"); EnsureSolo(main, solo); yield return _poll;
                }
                SelectSegment(_difficultyController, diffController, "_difficultySegmentedControl", "HandleDifficultySegmentedControlDidSelectCell", idx,
                    () => Convert.ToString(Prop(_difficultyController, diffController, "selectedDifficulty")) == song.Difficulty);
                _journal.Event("difficulty-selection-requested", song.Difficulty);
            }
            deadline = selectionDeadline;
            // Verify both detail and navigation keys, and wait for Play readiness.
            while (!ReadyView(detailController) || !KeyMatches(Prop(_detail, detail, "beatmapKey"), song) ||
                   !KeyMatches(Prop(_nav, nav, "beatmapKey"), song) || !PlayReady(detail))
            {
                contentGuard.Check(); CheckMenu(deadline, "matching ready beatmap key"); EnsureSolo(main, solo); yield return _poll;
            }
            EnsureSolo(main, solo);
            contentGuard.Check();
            _journal.Event("selection-verified", "index=" + index + "; " + Describe(song));
            if (_scenario.IsPlayback) _verifiedSolo = solo;
            else
            {
                _journal.Finish("completed", "Selection only; Play was not pressed.");
                if (_scenario.QuitOnComplete) Application.Quit();
            }
        }

        private object Resolve(SongSpec song)
        {
            object? level = Invoke(_loader, null, "GetLevelByHash", Static, new[] { typeof(string) }, song.Hash.ToUpperInvariant());
            if (level == null || !MatchesId(level, song)) throw new InvalidOperationException("Local level not found by exact hash: " + song.Hash);
            object? chars = Invoke(_level, level, "GetCharacteristics", Public, Type.EmptyTypes);
            if (!(chars is IEnumerable options)) throw new InvalidOperationException("No characteristics for " + song.Hash);
            foreach (object c in options)
            {
                if (CharacteristicName(c) != song.Characteristic) continue;
                object? difficulties = Invoke(_level, level, "GetDifficulties", Public, new[] { _characteristic }, c);
                if (IndexOf(difficulties, x => Convert.ToString(x) == song.Difficulty) >= 0) return level;
            }
            throw new InvalidOperationException("Requested characteristic/difficulty not installed: " + Describe(song));
        }

        private void SelectCategory(object category, string name)
        {
            var infoType = TypeOf(_mainMenu.Assembly, "SelectLevelCategoryViewController+LevelCategoryInfo");
            int idx = IndexOf(Field(_category, category, "_levelCategoryInfos"), x => Convert.ToString(Field(infoType, x, "levelCategory", Public)) == name);
            if (idx < 0) throw new InvalidOperationException("Category unavailable: " + name);
            SelectSegment(_category, category, "_levelFilterCategoryIconSegmentedControl", "LevelFilterCategoryIconSegmentedControlDidSelectCell", idx,
                () => Convert.ToString(Field(_category, category, "_prevSelectedLevelCategory")) == name);
        }

        private static void SelectSegment(Type owner, object target, string field, string handler, int idx, Func<bool> alreadyNotified)
        {
            object control = RequiredField(owner, target, field);
            Type? segmented = control.GetType();
            while (segmented != null && segmented.FullName != "HMUI.SegmentedControl") segmented = segmented.BaseType;
            if (segmented == null) throw new InvalidOperationException("Unexpected segmented control.");
            // Only call the exact selection API if it is present on this runtime. The probe did not include SegmentedControl itself.
            // This method usually updates the visual selection without firing the event; verify the resulting state via the caller.
            var select = segmented.GetMethod("SelectCellWithNumber", Public, null, new[] { typeof(int) }, null);
            if (select == null || select.ReturnType != typeof(void))
                throw new MissingMethodException("HMUI.SegmentedControl", "SelectCellWithNumber(Int32)");
            select.Invoke(control, new object[] { idx });
            // Use the exact game handler from ApiProbe to propagate selection through the menu model.
            if (!alreadyNotified())
                Invoke(owner, target, handler, Private, new[] { segmented, typeof(int) }, control, idx);
        }

        private bool TableContains(object table, object level)
        {
            if (!(Field(_table, table, "_beatmapLevels") is IEnumerable levels)) return false;
            var idField = _level.GetField("levelID", Public) ?? throw new MissingFieldException(_level.FullName, "levelID");
            string? targetId = Convert.ToString(idField.GetValue(level));
            foreach (object candidate in levels)
                if (candidate != null && string.Equals(Convert.ToString(idField.GetValue(candidate)), targetId, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        private bool SameLevel(object? a, object b) => a != null && string.Equals(Convert.ToString(Field(_level, a, "levelID", Public)), Convert.ToString(Field(_level, b, "levelID", Public)), StringComparison.OrdinalIgnoreCase);
        private bool MatchesId(object level, SongSpec song) => string.Equals(Convert.ToString(Field(_level, level, "levelID", Public)), "custom_level_" + song.Hash, StringComparison.OrdinalIgnoreCase);
        private string? CharacteristicName(object? c) => c == null || (c is Object o && o == null) ? null : Convert.ToString(Prop(_characteristic, c, "serializedName"));
        private bool KeyMatches(object? key, SongSpec song) => key != null &&
            string.Equals(Convert.ToString(Field(_key, key, "levelId", Public)), "custom_level_" + song.Hash, StringComparison.OrdinalIgnoreCase) &&
            CharacteristicName(Field(_key, key, "beatmapCharacteristic", Public)) == song.Characteristic &&
            Convert.ToString(Field(_key, key, "difficulty", Public)) == song.Difficulty;
        private bool PlayReady(object detail)
        {
            object? button = Prop(_detail, detail, "actionButton");
            return button is Behaviour behaviour && behaviour != null && behaviour.isActiveAndEnabled && Bool(button.GetType(), button, "interactable", Public);
        }
        private Object? FindUniqueActiveMain()
        {
            Object? found = null;
            foreach (var obj in Object.FindObjectsOfType(_mainFlow))
            {
                if (!ReadyFlow(obj)) continue;
                if (found != null) throw new InvalidOperationException("Multiple active main flows.");
                found = obj;
            }
            return found;
        }
        private object? Child(object main) => Prop(_flow, main, "childFlowCoordinator");
        private bool ReadyFlow(object? obj) => obj is Object unity && unity != null && Bool(_flow, obj, "isActivated", Public) && !Bool(_flow, obj, "isInTransition", Public);
        private bool ReadyView(object? obj) => obj is Object unity && unity != null && Bool(_view, obj, "isActivated", Public) && !Bool(_view, obj, "isInTransition", Public) && Bool(_view, obj, "enableUserInteractions", Public);
        private void EnsureRoot(object main, object menu)
        {
            CheckMenu(double.MaxValue, "startup wait");
            if (!ReadyFlow(main) || !ReadyView(menu) || Child(main) != null)
                throw new InvalidOperationException("Main menu changed during startup wait.");
        }
        private void EnsureSolo(object? main, object solo)
        {
            CheckMenu(double.MaxValue, "Solo selection");
            if ((main != null && !ReferenceEquals(Child(main), solo)) || !(solo is Object unity) || unity == null ||
                !Bool(_flow, solo, "isActivated", Public) || Child(solo) != null)
                throw new InvalidOperationException("Solo flow changed during selection.");
        }
        private double Deadline() => _journal.ElapsedSeconds + _scenario.MenuTimeoutSeconds;
        private void CheckMenu(double deadline, string stage)
        {
            if (SceneManager.GetActiveScene().name != "MainMenu") throw new InvalidOperationException("Left MainMenu during " + stage);
            if (_journal.ElapsedSeconds >= deadline) throw new TimeoutException("Timed out: " + stage);
        }
        private static string Describe(SongSpec s) => s.SongName + "; hash=" + s.Hash + "; characteristic=" + s.Characteristic + "; difficulty=" + s.Difficulty;
        private static int IndexOf(object? source, Func<object, bool> match)
        {
            if (!(source is IEnumerable entries)) return -1;
            int i = 0;
            foreach (object item in entries) { if (item != null && match(item)) return i; i++; }
            return -1;
        }
        private static Assembly ExactAssembly(string name, string mvid)
        {
            // Inspect assembly identities only. No GetTypes or unrestricted reflection scan.
            Assembly? found = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(a.GetName().Name, name, StringComparison.Ordinal)) continue;
                if (found != null) throw new InvalidOperationException("Multiple loaded assemblies named " + name);
                found = a;
            }
            if (found == null || found.ManifestModule.ModuleVersionId != Guid.Parse(mvid))
                throw new InvalidOperationException("Unverified or unloaded assembly: " + name + ". Use the exact probed binaries for this game version.");
            return found;
        }
        private static Type TypeOf(Assembly a, string name) => a.GetType(name, true)!;
        private static object? Field(Type t, object? target, string name, BindingFlags flags = Private) =>
            (t.GetField(name, flags) ?? throw new MissingFieldException(t.FullName, name)).GetValue(target);
        private static object RequiredField(Type t, object? target, string name) => Field(t, target, name) ?? throw new InvalidOperationException("Uninitialized field: " + t.Name + "." + name);
        private static object? Prop(Type t, object? target, string name, BindingFlags flags = Public) =>
            (t.GetProperty(name, flags) ?? throw new MissingMemberException(t.FullName, name)).GetValue(target, null);
        private static bool Bool(Type t, object? target, string name, BindingFlags flags) => (bool)Prop(t, target, name, flags)!;
        private static object? Invoke(Type t, object? target, string name, BindingFlags flags, Type[] parameters, params object[] args) =>
            (t.GetMethod(name, flags, null, parameters, null) ?? throw new MissingMethodException(t.FullName, name)).Invoke(target, args);
    }
}
