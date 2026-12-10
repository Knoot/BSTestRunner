using System;
using System.Reflection;

namespace BSTestRunner
{
    // Menu only. Latch the error even if a later selection becomes ready.
    // An earlier event subscriber can throw before our handler runs; the
    // bounded selection deadline remains the fallback in that case.
    internal sealed class SelectionContentGuard : IDisposable
    {
        private readonly object _controller;
        private readonly EventInfo _event;
        private readonly Delegate _handler;
        private bool _error;

        public SelectionContentGuard(Type controllerType, object controller)
        {
            _controller = controller;
            var contentType = controllerType.GetNestedType("ContentType", BindingFlags.Public)
                ?? throw new MissingMemberException(controllerType.Name, "ContentType");
            _event = controllerType.GetEvent("didChangeContentEvent", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                ?? throw new MissingMemberException(controllerType.Name, "didChangeContentEvent");
            var expected = typeof(Action<,>).MakeGenericType(controllerType, contentType);
            if (!contentType.IsEnum || _event.EventHandlerType != expected)
                throw new InvalidOperationException("Unexpected detail content event signature.");
            var method = typeof(SelectionContentGuard).GetMethod(nameof(OnContent), BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(controllerType, contentType);
            _handler = Delegate.CreateDelegate(expected, this, method);
            _event.AddEventHandler(_controller, _handler);
        }

        private void OnContent<TController, TContent>(TController controller, TContent content)
        {
            if (Convert.ToString(content) == "Error") _error = true;
        }

        public void Check()
        {
            if (_error) throw new InvalidOperationException("Level detail entered Error during selection; run rejected.");
        }

        public void Dispose() => _event.RemoveEventHandler(_controller, _handler);
    }
}
