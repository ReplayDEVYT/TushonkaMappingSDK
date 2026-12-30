using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Native = Il2CppSystem.Threading.Tasks;

namespace mizmii.CustomMapLoader.Features
{
    // Managed Task.Yield can resume on a worker under IL2CPP. The raid's native
    // objects and Unity API must only be touched on the game's Update thread.
    internal readonly struct RaidFrame : INotifyCompletion
    {
        internal static RaidFrame Next => default;
        public RaidFrame GetAwaiter() => this;
        public bool IsCompleted => false;
        public void OnCompleted(Action continuation) => Plugin.NextFrame(continuation);
        public void GetResult() { }

        internal static async Task Complete(Native.Task operation)
        {
            if (operation == null)
                throw new InvalidOperationException("The game returned a null operation.");

            while (!operation.IsCompleted)
                await Next;

            if (operation.IsCanceled)
                throw new OperationCanceledException();
            if (operation.IsFaulted)
                throw new InvalidOperationException(operation.Exception?.ToString() ?? "Native operation failed.");
        }

        internal static async Task<T> Result<T>(Native.Task<T> operation)
        {
            await Complete(operation);
            return operation.Result;
        }
    }
}
