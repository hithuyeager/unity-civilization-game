using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Pure collection of captured monster data.
    /// </summary>
    [Serializable]
    public sealed class MonsterBag
    {
        private readonly List<MonsterData> _monsters = new();

        /// <summary>
        /// Gets the captured monster records.
        /// </summary>
        public IReadOnlyList<MonsterData> Monsters => _monsters;

        /// <summary>
        /// Adds a captured monster to the bag.
        /// </summary>
        public void AddMonster(MonsterData data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            _monsters.Add(data);
        }

        /// <summary>
        /// Logs the contents of the bag to the Console.
        /// </summary>
        public void LogBag()
        {
            if (_monsters.Count == 0)
            {
                Debug.Log("Monster bag is empty.");
                return;
            }

            StringBuilder contents = new();
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (i > 0)
                {
                    contents.Append(", ");
                }

                MonsterData monster = _monsters[i];
                contents.Append(monster.Species);
                contents.Append(" (");
                contents.Append(monster.Id);
                contents.Append(')');
            }

            Debug.Log($"Monster bag ({_monsters.Count}): {contents}");
        }
    }
}
