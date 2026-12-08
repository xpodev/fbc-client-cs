#if UNITY_5_3_OR_NEWER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Xpo.Feedback
{
    /// <summary>
    /// Hidden object that drives the SDK from Unity's main thread: it runs web requests
    /// queued from other threads, completes retry delays, pumps every client each frame,
    /// and flushes analytics when the app is paused or quits.
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class FeedbackRunner : MonoBehaviour
    {
        private static FeedbackRunner _instance;
        private static int _mainThreadId = -1;
        private static readonly ConcurrentQueue<Action> Actions = new ConcurrentQueue<Action>();
        private static readonly List<FeedbackClient> Clients = new List<FeedbackClient>();
        private static readonly List<KeyValuePair<DateTime, TaskCompletionSource<bool>>> Timers =
            new List<KeyValuePair<DateTime, TaskCompletionSource<bool>>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void CaptureMainThread()
        {
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        internal static bool IsMainThread =>
            _mainThreadId == -1 || Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        /// <summary>Create the runner. Must be called on the main thread.</summary>
        internal static void Ensure()
        {
            if (_mainThreadId == -1) _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            if (_instance != null) return;
            if (!IsMainThread)
                throw new InvalidOperationException("Create the FeedbackClient on Unity's main thread (for example in Awake).");
            var go = new GameObject("[Xpo Feedback]") { hideFlags = HideFlags.HideInHierarchy };
            if (Application.isPlaying) DontDestroyOnLoad(go);
            _instance = go.AddComponent<FeedbackRunner>();
        }

        internal static void Register(FeedbackClient client)
        {
            lock (Clients)
                if (!Clients.Contains(client)) Clients.Add(client);
        }

        internal static void Unregister(FeedbackClient client)
        {
            lock (Clients) Clients.Remove(client);
        }

        /// <summary>Run now when on the main thread, otherwise on the next frame.</summary>
        internal static void RunOnMainThread(Action action)
        {
            if (IsMainThread) action();
            else Actions.Enqueue(action);
        }

        /// <summary>A delay completed by the frame loop (works on WebGL, ignores Time.timeScale).</summary>
        internal static Task Delay(TimeSpan delay)
        {
            var tcs = new TaskCompletionSource<bool>();
            lock (Timers) Timers.Add(new KeyValuePair<DateTime, TaskCompletionSource<bool>>(DateTime.UtcNow + delay, tcs));
            return tcs.Task;
        }

        private void Update()
        {
            while (Actions.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning(FeedbackClient.LogPrefix + " " + ex.Message);
                }
            }

            var now = DateTime.UtcNow;
            List<TaskCompletionSource<bool>> due = null;
            lock (Timers)
            {
                for (var i = Timers.Count - 1; i >= 0; i--)
                {
                    if (Timers[i].Key > now) continue;
                    (due ?? (due = new List<TaskCompletionSource<bool>>())).Add(Timers[i].Value);
                    Timers.RemoveAt(i);
                }
            }
            if (due != null)
                foreach (var tcs in due) tcs.TrySetResult(true);

            foreach (var client in Snapshot()) client.Pump(DateTimeOffset.UtcNow);
        }

        private void OnApplicationPause(bool paused)
        {
            // Mobile: the app may be killed while in the background, so send what we have.
            if (paused) FlushAll();
        }

        private void OnApplicationQuit() => FlushAll();

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private static void FlushAll()
        {
            foreach (var client in Snapshot()) _ = client.FlushAsync();
        }

        private static FeedbackClient[] Snapshot()
        {
            lock (Clients) return Clients.ToArray();
        }

        /// <summary>Forget everything between play sessions when domain reload is disabled.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            while (Actions.TryDequeue(out _)) { }
            lock (Timers) Timers.Clear();
            lock (Clients) Clients.Clear();
            _instance = null;
        }
    }
}
#endif
