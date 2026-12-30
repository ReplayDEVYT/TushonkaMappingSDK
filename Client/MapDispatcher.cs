using System;
using System.Collections.Generic;
using UnityEngine;

namespace mizmii.CustomMapLoader
{
    // BepInEx owns the persistent host. Never call Unity from HTTP continuations.
    internal sealed class MapDispatcher : MonoBehaviour
    {
        public MapDispatcher(IntPtr ptr) : base(ptr) { }

        private static readonly object Gate = new();
        private static Queue<Action> _pending = new();
        private Queue<Action> _frame = new();

        internal static void Post(Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            lock (Gate) _pending.Enqueue(callback);
        }

        private void Update()
        {
            lock (Gate)
            {
                if (_pending.Count == 0) return;
                // Work posted by an action always starts on a later update.
                (_pending, _frame) = (_frame, _pending);
            }
            while (_frame.TryDequeue(out var callback))
            {
                try { callback(); }
                catch (Exception ex) { Plugin.LogSource.LogError($"Map callback failed: {ex}"); }
            }
        }
    }
}
