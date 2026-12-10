using System;
using System.Runtime.InteropServices;
using System.Reflection;
using Object = UnityEngine.Object;

namespace BSTestRunner
{
    // Native level lifecycle, not the audio sample clock. All callbacks run on
    // the game's main thread. Only two timestamps are retained per song.
    internal sealed class GameplayTiming1408 : IDisposable
    {
        private readonly RunJournal _journal;
        private readonly Type _type;
        private readonly FieldInfo _state;
        private readonly EventInfo _started, _finished;
        private readonly Action _onStart, _onFinish;
        private Object? _manager;
        private bool _startAttached, _finishAttached;
        private int _starts, _finishes;
        private long _start, _end;
        private readonly long _frequency;
        private bool _counterFailed;

        // Mono Stopwatch ticks may be process-relative. PresentMon uses the
        // absolute Windows performance counter, so read the same native clock.
        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryPerformanceCounter(out long value);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryPerformanceFrequency(out long value);

        public GameplayTiming1408(Assembly main, RunJournal journal)
        {
            if (!QueryPerformanceFrequency(out long frequency) || frequency <= 0 ||
                !QueryPerformanceCounter(out long tick) || tick <= 0)
                throw new InvalidOperationException("Windows QPC unavailable.");
            _frequency = frequency;
            _journal = journal;
            _type = main.GetType("StandardLevelGameplayManager", true)!;
            _state = _type.GetField("_gameState", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                ?? throw new MissingFieldException(_type.Name, "_gameState");
            _started = GetActionEvent("levelDidStartEvent");
            _finished = GetActionEvent("levelFinishedEvent");
            _onStart = OnStart;
            _onFinish = OnFinish;
        }

        private EventInfo GetActionEvent(string name)
        {
            var ev = _type.GetEvent(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (ev == null || ev.EventHandlerType != typeof(Action) || ev.GetAddMethod() == null || ev.GetRemoveMethod() == null)
                throw new MissingMemberException(_type.Name, name);
            return ev;
        }

        public bool TryAttach()
        {
            Object? found = null;
            foreach (Object obj in Object.FindObjectsOfType(_type))
            {
                if (found != null) throw new InvalidOperationException("Multiple gameplay managers for timing.");
                found = obj;
            }
            if (found == null) return false;
            if (Convert.ToString(_state.GetValue(found)) != "Intro")
                throw new InvalidOperationException("Gameplay timing attached too late: expected Intro state.");
            _manager = found;
            _started.AddEventHandler(found, _onStart);
            _startAttached = true;
            _finished.AddEventHandler(found, _onFinish);
            _finishAttached = true;
            _journal.Event("gameplay-timing-armed", "StandardLevelGameplayManager; state=Intro");
            return true;
        }

        private void OnStart()
        {
            if (!QueryPerformanceCounter(out long tick)) _counterFailed = true;
            if (++_starts == 1) _start = tick;
        }

        private void OnFinish()
        {
            if (!QueryPerformanceCounter(out long tick)) _counterFailed = true;
            if (++_finishes == 1) _end = tick;
        }

        public void WriteVerifiedWindow(string detail)
        {
            if (_counterFailed || _starts != 1 || _finishes != 1 || _start <= 0 || _end <= _start)
                throw new InvalidOperationException("Missing/duplicate/unordered native gameplay events: starts=" + _starts + "; finishes=" + _finishes);
            _journal.GameplayWindow(detail, _start, _end, _frequency);
        }

        public void Dispose()
        {
            // Unity's destroyed-object equality is not appropriate for a managed
            // event target. Remove the exact delegates even after scene teardown.
            if (ReferenceEquals(_manager, null)) return;
            try
            {
                if (_startAttached) _started.RemoveEventHandler(_manager, _onStart);
            }
            finally
            {
                try { if (_finishAttached) _finished.RemoveEventHandler(_manager, _onFinish); }
                finally { _manager = null; _startAttached = _finishAttached = false; }
            }
        }
    }
}
