using System;
using System.Collections.Generic;
using UnityEngine;

namespace Civilization.DayNight
{
    /// <summary>
    /// Pure validation record for one candidate nighttime raid spawn point.
    /// </summary>
    public readonly struct NightRaidSpawnCandidate
    {
        public NightRaidSpawnCandidate(
            Vector3 position,
            bool isExterior,
            bool isWalkable,
            bool isClear,
            bool isInsideMap)
        {
            Position = position;
            IsExterior = isExterior;
            IsWalkable = isWalkable;
            IsClear = isClear;
            IsInsideMap = isInsideMap;
        }

        public Vector3 Position { get; }
        public bool IsExterior { get; }
        public bool IsWalkable { get; }
        public bool IsClear { get; }
        public bool IsInsideMap { get; }

        public bool IsValid =>
            IsExterior &&
            IsWalkable &&
            IsClear &&
            IsInsideMap &&
            IsFinite(Position);

        private static bool IsFinite(Vector3 position)
        {
            return IsFinite(position.x) && IsFinite(position.y) && IsFinite(position.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    /// <summary>
    /// Deterministically selects a complete wave of exterior spawn points or nothing.
    /// </summary>
    public static class NightRaidSpawnSelector
    {
        public static bool TrySelect(
            IReadOnlyList<NightRaidSpawnCandidate> candidates,
            int count,
            float minimumSeparation,
            List<Vector3> selected)
        {
            if (selected == null)
            {
                throw new ArgumentNullException(nameof(selected));
            }

            selected.Clear();
            if (candidates == null || count <= 0)
            {
                return count == 0;
            }

            float spacing = Mathf.Max(
                0f,
                float.IsNaN(minimumSeparation) || float.IsInfinity(minimumSeparation)
                    ? 0f
                    : minimumSeparation);
            float spacingSquared = spacing * spacing;
            for (int i = 0; i < candidates.Count && selected.Count < count; i++)
            {
                NightRaidSpawnCandidate candidate = candidates[i];
                if (!candidate.IsValid)
                {
                    continue;
                }

                bool tooClose = false;
                for (int j = 0; j < selected.Count; j++)
                {
                    Vector3 delta = candidate.Position - selected[j];
                    delta.y = 0f;
                    if (delta.sqrMagnitude < spacingSquared)
                    {
                        tooClose = true;
                        break;
                    }
                }

                if (!tooClose)
                {
                    selected.Add(candidate.Position);
                }
            }

            if (selected.Count == count)
            {
                return true;
            }

            selected.Clear();
            return false;
        }
    }
}
