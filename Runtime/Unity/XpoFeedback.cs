#if UNITY_5_3_OR_NEWER
using System;
using UnityEngine;

namespace Xpo.Feedback
{
    /// <summary>
    /// The game's shared <see cref="FeedbackClient"/>. Initialize it once at startup (or add a
    /// <see cref="FeedbackSetup"/> component to your first scene), then use
    /// <see cref="Client"/> anywhere.
    /// </summary>
    public static class XpoFeedback
    {
        /// <summary>The shared client, or null before <see cref="Initialize(FeedbackClientOptions)"/>.</summary>
        public static FeedbackClient Client { get; private set; }

        public static bool IsInitialized => Client != null;

        /// <summary>Raised when the shared client is created.</summary>
        public static event Action<FeedbackClient> Initialized;

        /// <summary>Create the shared client. Call it on the main thread, e.g. in Awake. Later calls return the existing client.</summary>
        public static FeedbackClient Initialize(FeedbackClientOptions options)
        {
            if (Client != null)
            {
                Debug.LogWarning(FeedbackClient.LogPrefix + " already initialized; keeping the existing client.");
                return Client;
            }
            Client = new FeedbackClient(options);
            Initialized?.Invoke(Client);
            return Client;
        }

        /// <summary>Create the shared client with default options.</summary>
        public static FeedbackClient Initialize(string key, string baseUrl) =>
            Initialize(new FeedbackClientOptions { Key = key, BaseUrl = baseUrl });

        /// <summary>Stop the shared client (queued analytics are sent in the background).</summary>
        public static void Shutdown()
        {
            Client?.Dispose();
            Client = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // With "Enter Play Mode Options" (no domain reload), statics survive between runs.
            Client?.Dispose();
            Client = null;
            Initialized = null;
        }
    }
}
#endif
