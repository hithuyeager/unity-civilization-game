using UnityEngine;

namespace Civilization.World
{
    /// <summary>
    /// Thin contract shared by hostile targets that assigned guards and the gate boss can fight.
    /// </summary>
    public interface IDefenderTarget
    {
        Vector3 TargetPosition { get; }
        bool IsTargetable { get; }
        bool TakeDamageFromDefender(float amount, DefenderHandle attacker);
    }
}
