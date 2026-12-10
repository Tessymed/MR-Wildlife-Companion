using System;
using System.Collections.Generic;
using UnityEngine;

namespace MRWildlife.Core
{
    public enum AnimalEventType
    {
        RoomReady,
        TrackingStateChanged,
        Spawned,
        BehaviorStarted,
        Perched,
        FlightStarted,
        Climbing,
        Foraging,
        Preening,
        CallPlayed,
        Alerted,
        Approached,
        Retreated,
        UserGestureDetected,
        EncounterEnded
    }

    /// <summary>
    /// Structured event payload implementing PRD Section 9 ("Event contract example").
    /// Always explicitly tags simulated actions with EvidenceType = "authored_simulation"
    /// so the AI Naturalist never misrepresents a simulation as a real field observation.
    /// </summary>
    [Serializable]
    public struct AnimalContextEvent
    {
        public AnimalEventType eventType;
        public string speciesId;
        public string behaviorId;
        public string factualLabel;
        public string surfaceType;
        public string evidenceType;
        public string metadata;
        public string timestampUtc;

        public static AnimalContextEvent CreateSimulationEvent(
            AnimalEventType type,
            string speciesId,
            string behaviorId,
            string factualLabel,
            SemanticSurfaceCategory surfaceCategory,
            string metadata = "")
        {
            return new AnimalContextEvent
            {
                eventType = type,
                speciesId = speciesId ?? string.Empty,
                behaviorId = behaviorId ?? string.Empty,
                factualLabel = factualLabel ?? string.Empty,
                surfaceType = surfaceCategory.ToString().ToLowerInvariant(),
                evidenceType = "authored_simulation",
                metadata = metadata ?? string.Empty,
                timestampUtc = DateTime.UtcNow.ToString("O")
            };
        }

        public string ToJson()
        {
            return JsonUtility.ToJson(this);
        }
    }

    /// <summary>
    /// Decoupled in-memory event bus linking Animal Runtime, Audio, UI, and the AI Naturalist context window.
    /// Runs synchronously on main thread with zero network blocking (PRD Section 9 & 11).
    /// </summary>
    public sealed class AnimalEventBus
    {
        private static AnimalEventBus _instance;
        public static AnimalEventBus Instance => _instance ??= new AnimalEventBus();

        private readonly Queue<AnimalContextEvent> _history = new Queue<AnimalContextEvent>();
        private const int MaxHistoryCount = 32;

        public event Action<AnimalContextEvent> OnEventPublished;

        public AnimalContextEvent? LatestBehaviorEvent { get; private set; }

        public void Publish(AnimalContextEvent evt)
        {
            if (string.IsNullOrEmpty(evt.timestampUtc))
                evt.timestampUtc = DateTime.UtcNow.ToString("O");

            if (string.IsNullOrEmpty(evt.evidenceType))
                evt.evidenceType = "authored_simulation";

            _history.Enqueue(evt);
            while (_history.Count > MaxHistoryCount)
                _history.Dequeue();

            if (evt.eventType != AnimalEventType.RoomReady &&
                evt.eventType != AnimalEventType.TrackingStateChanged)
            {
                LatestBehaviorEvent = evt;
            }

            OnEventPublished?.Invoke(evt);
        }

        public List<AnimalContextEvent> GetRecentEvents(int count = 8)
        {
            var snapshot = new List<AnimalContextEvent>(_history);
            if (snapshot.Count <= count)
                return snapshot;

            return snapshot.GetRange(snapshot.Count - count, count);
        }

        public void ResetSession()
        {
            _history.Clear();
            LatestBehaviorEvent = null;
        }
    }
}
