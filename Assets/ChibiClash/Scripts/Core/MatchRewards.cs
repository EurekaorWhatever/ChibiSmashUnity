using System.Collections.Generic;
using UnityEngine;

namespace ChibiClash
{
    /// <summary>The local player's end-of-match numbers that rewards and quests read (from the deterministic sim).</summary>
    public struct MatchStatsForRewards
    {
        /// <summary>The local player won (a draw is neither a win nor a loss).</summary>
        public bool Won, Lost;
        /// <summary>Opponent was the CPU (PvE).</summary>
        public bool Pve;
        /// <summary>Training matches give nothing (MC:198).</summary>
        public bool Training;
        public int CombosLanded, UltsUsed, Parries;
    }

    /// <summary>
    /// Match rewards, a straight port of MatchController.AwardRewards (MC:195-225, GDD 4.3): match coins (PvE 50/15,
    /// PvP 40/15), quest progress (win, pve, combo, ult, parry) and
    /// profile stats. Pure apart from writing <paramref name="save"/>; the caller persists it.
    /// </summary>
    public static class MatchRewards
    {
        /// <summary>Apply the rewards to <paramref name="save"/>, append the lines to <paramref name="log"/>, return the coins earned.</summary>
        /// <example><code>int coins = MatchRewards.Award(gm.Save, stats, rewardLog); gm.Save.Save();</code></example>
        public static int Award(SaveData save, in MatchStatsForRewards m, List<string> log)
        {
            if (m.Training) return 0;
            int before = save.coins;

            int matchCoins = m.Pve ? (m.Won ? 50 : 15) : (m.Won ? 40 : 15);
            log.Add(Loc.T(m.Pve ? (m.Won ? "rewards.pve_victory" : "rewards.pve_match") : m.Won ? "rewards.victory" : "rewards.match_played", matchCoins));
            save.coins += matchCoins;

            if (m.Won) save.Progress("win", 1, log);
            if (m.Won && m.Pve) save.Progress("pve", 1, log);
            save.Progress("combo", m.CombosLanded, log);
            save.Progress("ult", m.UltsUsed, log);
            save.Progress("parry", m.Parries, log);

            save.matches++;
            if (m.Won) save.wins++;
            else if (m.Lost) save.losses++;
            return save.coins - before;
        }
    }
}
