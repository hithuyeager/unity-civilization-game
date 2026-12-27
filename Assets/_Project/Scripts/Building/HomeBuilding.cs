using System;
using Civilization.Player;
using UnityEngine;

namespace Civilization.Building
{
    /// <summary>
    /// Provides a home interaction that restores player hunger.
    /// </summary>
    public sealed class HomeBuilding : MonoBehaviour
    {
        /// <summary>
        /// Restores the player's hunger to its maximum and logs the result.
        /// </summary>
        public void EatAtHome(PlayerState playerState)
        {
            if (playerState == null)
            {
                throw new ArgumentNullException(nameof(playerState));
            }

            playerState.Hunger = playerState.MaxHunger;
            Debug.Log($"Home restored player hunger to {playerState.Hunger}.", this);
        }
    }
}
