using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace ZhiZai
{
    [Serializable] public sealed class PlanOrder
    {
        public int length, width, height, lanes, capacity;
    }

    [Serializable] public sealed class PlanBox
    {
        public string code;
        public int lane, stop, kg, x, length, width, height;
    }

    [Serializable] public sealed class PlanEvent
    {
        public int lane, stop;
        public string code, action;
    }

    [Serializable] public sealed class PlanLayout
    {
        public PlanBox[] boxes;
        public PlanEvent[] events;
        public float offset, center, utilization;
        public int moves;
    }

    [Serializable] public sealed class PlanSnapshot
    {
        public string version;
        public PlanOrder order;
        public PlanLayout plan;

        public static PlanSnapshot Parse(string json)
        {
            var snapshot = JsonUtility.FromJson<PlanSnapshot>(json);
            if (snapshot?.order == null || snapshot.plan?.boxes == null ||
                snapshot.plan.boxes.Length == 0 || snapshot.plan.events == null)
                throw new FormatException("The response is missing order or plan fields.");
            return snapshot;
        }
    }

    public sealed class Replay
    {
        private readonly Dictionary<string, PlanBox> boxes = new Dictionary<string, PlanBox>();
        private readonly HashSet<string> present = new HashSet<string>();
        private readonly PlanEvent[] events;
        public int Step { get; private set; }
        public int Count => events.Length;
        public PlanEvent Current => Step == 0 ? null : events[Step - 1];
        public PlanEvent Next => Step == Count ? null : events[Step];

        public Replay(PlanSnapshot snapshot)
        {
            var order = snapshot.order;
            if (order.length <= 0 || order.width <= 0 || order.height <= 0 ||
                order.lanes < 1 || order.lanes > 3 || snapshot.plan.boxes.Length > 60)
                throw new FormatException("Invalid trailer size or lane count.");
            foreach (PlanBox box in snapshot.plan.boxes)
            {
                if (box == null || !IsBoxValid(box, order) || !boxes.TryAdd(box.code, box))
                    throw new FormatException("Invalid or repeated box in layout.");
            }

            events = snapshot.plan.events;
            // Verify the complete trace before replacing the active plan.
            SetStep(0);
            int stop = 0;
            var removed = new HashSet<string>();
            var parked = new HashSet<string>();
            int moves = 0;
            foreach (PlanEvent action in events)
            {
                if (action == null || string.IsNullOrEmpty(action.code) ||
                    !boxes.TryGetValue(action.code, out var box) || action.lane != box.lane ||
                    action.stop < stop || (action.stop != stop && parked.Count != 0))
                    throw new FormatException("Invalid route or event box.");
                stop = action.stop;
                switch (action.action)
                {
                    case "卸货":
                        if (box.stop != stop || !present.Remove(box.code) || !removed.Add(box.code))
                            throw new FormatException("Unloading does not match the box stop.");
                        break;
                    case "暂移":
                        if (box.stop <= stop || !present.Remove(box.code) || !parked.Add(box.code))
                            throw new FormatException("Temporary removal does not match replay state.");
                        moves++;
                        break;
                    case "放回":
                        if (!parked.Remove(box.code) || !present.Add(box.code))
                            throw new FormatException("Restored box was not parked.");
                        break;
                    default: throw new FormatException("Unknown unloading event.");
                }
            }
            if (present.Count != 0 || parked.Count != 0 || moves != snapshot.plan.moves)
                throw new FormatException("Incomplete trace or inconsistent move count.");
            SetStep(0);
        }

        private static bool IsBoxValid(PlanBox box, PlanOrder trailer) =>
            !string.IsNullOrEmpty(box.code) && Regex.IsMatch(box.code, @"^[A-Za-z0-9][A-Za-z0-9_-]{0,19}$") &&
            box.lane >= 1 && box.lane <= trailer.lanes && box.stop >= 1 && box.stop <= 99 &&
            box.kg > 0 && box.x >= 0 && box.length > 0 && box.x <= trailer.length - box.length &&
            box.width > 0 && box.width <= (float)trailer.width / trailer.lanes &&
            box.height > 0 && box.height <= trailer.height;

        public bool Contains(string code) => present.Contains(code);

        public void SetStep(int step)
        {
            Step = Mathf.Clamp(step, 0, Count);
            present.Clear();
            foreach (string code in boxes.Keys) present.Add(code);
            for (int i = 0; i < Step; i++)
            {
                var action = events[i];
                if (action.action == "放回") present.Add(action.code);
                else present.Remove(action.code);
            }
        }

        public void NextStop()
        {
            if (Next == null) return;
            int stop = Current?.stop ?? 0;
            for (int i = Step; i < Count; i++)
            {
                if (events[i].stop > stop)
                {
                    SetStep(i + 1);
                    return;
                }
            }
            SetStep(Count);
        }
    }
}
