using System;
using System.Collections.Generic;

namespace Shade
{
    /// <summary>
    /// Spring described the Apple way: damping ratio + response (seconds).
    /// Always animates from the current value and keeps velocity on retarget,
    /// so every motion can be interrupted and reversed at any instant.
    /// </summary>
    sealed class Spring
    {
        public float Value, Velocity, Target;
        public float Response = 0.35f, Damping = 1f, Eps = 0.0015f;
        public bool Active;

        public Spring(float v) { Value = Target = v; }

        public void Step(float dt)
        {
            if (!Active) return;
            float w = (float)(2 * Math.PI / Math.Max(0.02f, Response));
            float k = w * w, c = 2 * Damping * w;
            int n = Math.Max(1, (int)Math.Ceiling(dt / 0.004f));
            float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                float a = -k * (Value - Target) - c * Velocity;
                Velocity += a * h;
                Value += Velocity * h;
            }
            if (Math.Abs(Value - Target) < Eps && Math.Abs(Velocity) < Eps * 12)
            {
                Value = Target; Velocity = 0; Active = false;
            }
        }
    }

    sealed class Animator
    {
        readonly Dictionary<string, Spring> _d = new Dictionary<string, Spring>();
        public static float Speed = 1f; // < 1 when the user prefers reduced motion

        public float this[string k] => _d.TryGetValue(k, out var s) ? s.Value : 0f;

        public float Get(string k, float init)
        {
            if (!_d.TryGetValue(k, out var s)) { s = new Spring(init); _d[k] = s; }
            return s.Value;
        }

        public bool IsActive(string k) => _d.TryGetValue(k, out var s) && s.Active;

        public void To(string k, float target, float response = 0.3f, float damping = 1f, float init = 0f, float eps = 0.0015f)
        {
            if (!_d.TryGetValue(k, out var s)) { s = new Spring(init); _d[k] = s; }
            s.Target = target; s.Response = response * Speed; s.Damping = damping; s.Eps = eps;
            s.Active = s.Value != target || s.Velocity != 0;
        }

        public void Set(string k, float v)
        {
            if (!_d.TryGetValue(k, out var s)) { s = new Spring(v); _d[k] = s; }
            s.Value = s.Target = v; s.Velocity = 0; s.Active = false;
        }

        List<string> _dead = new List<string>();

        /// <returns>true while anything is still moving</returns>
        public bool Step(float dt)
        {
            bool any = false;
            foreach (var kv in _d)
            {
                var s = kv.Value;
                if (!s.Active) continue;
                s.Step(dt);
                if (s.Active) any = true;
                else if (s.Target == 0 && (kv.Key.StartsWith("hov:") || kv.Key.StartsWith("prs:") || kv.Key.StartsWith("cp:")))
                    _dead.Add(kv.Key);
            }
            if (_dead.Count > 0) { foreach (var k in _dead) _d.Remove(k); _dead.Clear(); }
            return any;
        }
    }
}
