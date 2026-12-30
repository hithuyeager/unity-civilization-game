using System.Collections.Generic;
using Civilization.Clan;
using Civilization.World;
using NUnit.Framework;

namespace Civilization.Tests
{
    public sealed class GateDefenseAndClanTests
    {
        private static GateDefenseSession CreateSession()
        {
            return new GateDefenseSession(
                healFractionPerSecond: 0.1f,
                healDelaySeconds: 2f,
                guardDownSeconds: 5f,
                bossDownSeconds: 10f);
        }

        [Test]
        public void SessionRegistersDefendersAndPreservesHealthRatioWhenMaxHpChanges()
        {
            GateDefenseSession session = CreateSession();
            DefenderHandle guard = DefenderHandle.ForGuard("guard-1");
            DefenderHandle boss = DefenderHandle.ForBoss("dragon");

            Assert.IsFalse(session.IsAvailable(guard));
            Assert.IsFalse(session.IsDown(guard));
            Assert.IsFalse(session.TryGetHealth(guard, out GateDefenseSession.HealthSnapshot missing));

            session.RegisterOrUpdateMaxHp(guard, 100f);
            session.RegisterOrUpdateMaxHp(boss, 200f);

            Assert.IsTrue(session.TryGetHealth(guard, out GateDefenseSession.HealthSnapshot guardHealth));
            Assert.AreEqual(100f, guardHealth.CurrentHp, 0.0001f);
            Assert.AreEqual(100f, guardHealth.MaxHp, 0.0001f);
            Assert.IsFalse(guardHealth.IsDown);
            Assert.IsTrue(session.IsAvailable(guard));
            Assert.IsFalse(session.IsDown(guard));

            Assert.IsTrue(session.ApplyDamage(guard, 20f).Applied);
            session.SetMaxHp(guard, 50f);
            Assert.IsTrue(session.TryGetHealth(guard, out guardHealth));
            Assert.AreEqual(40f, guardHealth.CurrentHp, 0.0001f);
            Assert.AreEqual(50f, guardHealth.MaxHp, 0.0001f);

            session.RegisterOrUpdateMaxHp(guard, 200f);
            Assert.IsTrue(session.TryGetHealth(guard, out guardHealth));
            Assert.AreEqual(160f, guardHealth.CurrentHp, 0.0001f);
            Assert.AreEqual(200f, guardHealth.MaxHp, 0.0001f);

            session.SetMaxHp(DefenderHandle.ForGuard("missing"), 999f);
            Assert.IsFalse(session.TryGetHealth(DefenderHandle.ForGuard("missing"), out _));

            Assert.IsTrue(session.TryGetHealth(boss, out GateDefenseSession.HealthSnapshot bossHealth));
            Assert.AreEqual(200f, bossHealth.MaxHp, 0.0001f);
        }

        [Test]
        public void DamageRejectsInvalidAmountsAndKnocksOutDefenders()
        {
            GateDefenseSession session = CreateSession();
            DefenderHandle guard = DefenderHandle.ForGuard("guard-1");
            DefenderHandle boss = DefenderHandle.ForBoss("dragon");
            session.RegisterOrUpdateMaxHp(guard, 100f);
            session.RegisterOrUpdateMaxHp(boss, 150f);

            Assert.IsFalse(session.ApplyDamage(DefenderHandle.ForGuard("missing"), 10f).Applied);
            Assert.IsFalse(session.ApplyDamage(guard, 0f).Applied);
            Assert.IsFalse(session.ApplyDamage(guard, -10f).Applied);
            Assert.IsFalse(session.ApplyDamage(guard, float.NaN).Applied);
            Assert.IsFalse(session.ApplyDamage(guard, float.PositiveInfinity).Applied);
            Assert.AreEqual(100f, GetCurrentHp(session, guard), 0.0001f);

            GateDefenseSession.DamageResult partial = session.ApplyDamage(guard, 30f);
            Assert.IsTrue(partial.Applied);
            Assert.IsFalse(partial.KnockedOut);
            Assert.AreEqual(70f, GetCurrentHp(session, guard), 0.0001f);
            Assert.IsTrue(session.IsAvailable(guard));

            GateDefenseSession.DamageResult knockout = session.ApplyDamage(guard, 70f);
            Assert.IsTrue(knockout.Applied);
            Assert.IsTrue(knockout.KnockedOut);
            Assert.AreEqual(0f, GetCurrentHp(session, guard), 0.0001f);
            Assert.IsTrue(session.IsDown(guard));
            Assert.IsFalse(session.IsAvailable(guard));
            Assert.IsFalse(session.ApplyDamage(guard, 10f).Applied);

            GateDefenseSession.DamageResult overkill = session.ApplyDamage(boss, 1000f);
            Assert.IsTrue(overkill.Applied);
            Assert.IsTrue(overkill.KnockedOut);
            Assert.AreEqual(0f, GetCurrentHp(session, boss), 0.0001f);
            Assert.IsTrue(session.IsDown(boss));
        }

        [Test]
        public void DownDefendersRecoverOnlyAfterTheirOwnDownTimers()
        {
            GateDefenseSession session = CreateSession();
            DefenderHandle guard = DefenderHandle.ForGuard("guard-1");
            DefenderHandle boss = DefenderHandle.ForBoss("dragon");
            session.RegisterOrUpdateMaxHp(guard, 100f);
            session.RegisterOrUpdateMaxHp(boss, 150f);
            session.ApplyDamage(guard, 200f);
            session.ApplyDamage(boss, 200f);

            session.Tick(4.9f);
            Assert.IsTrue(session.IsDown(guard));
            Assert.IsTrue(session.IsDown(boss));

            session.Tick(0.2f);
            Assert.IsFalse(session.IsDown(guard));
            Assert.IsTrue(session.IsAvailable(guard));
            Assert.AreEqual(100f, GetCurrentHp(session, guard), 0.0001f);
            Assert.IsTrue(session.IsDown(boss));
            Assert.AreEqual(0f, GetCurrentHp(session, boss), 0.0001f);

            session.Tick(4.8f);
            Assert.IsTrue(session.IsDown(boss));

            session.Tick(0.2f);
            Assert.IsFalse(session.IsDown(boss));
            Assert.IsTrue(session.IsAvailable(boss));
            Assert.AreEqual(150f, GetCurrentHp(session, boss), 0.0001f);
        }

        [Test]
        public void HealingWaitsForDelayThenHealsFractionAndStopsAtMax()
        {
            GateDefenseSession session = CreateSession();
            DefenderHandle guard = DefenderHandle.ForGuard("guard-1");
            session.RegisterOrUpdateMaxHp(guard, 100f);
            session.ApplyDamage(guard, 50f);

            session.Tick(1.9f);
            Assert.AreEqual(50f, GetCurrentHp(session, guard), 0.0001f);

            session.Tick(0.2f);
            Assert.AreEqual(51f, GetCurrentHp(session, guard), 0.0001f);

            session.Tick(1f);
            Assert.AreEqual(61f, GetCurrentHp(session, guard), 0.0001f);

            session.Tick(100f);
            Assert.AreEqual(100f, GetCurrentHp(session, guard), 0.0001f);

            session.ApplyDamage(guard, 10f);
            session.Tick(1.9f);
            Assert.AreEqual(90f, GetCurrentHp(session, guard), 0.0001f);
            session.Tick(0.1f);
            Assert.AreEqual(90f, GetCurrentHp(session, guard), 0.0001f);
            session.Tick(0.5f);
            Assert.AreEqual(95f, GetCurrentHp(session, guard), 0.0001f);

            session.Tick(0f);
            session.Tick(-5f);
            session.Tick(float.NaN);
            session.Tick(float.PositiveInfinity);
            Assert.AreEqual(95f, GetCurrentHp(session, guard), 0.0001f);
        }

        [Test]
        public void SetMaxHpKeepsDownDefenderDownAndResetClearsHandles()
        {
            GateDefenseSession session = CreateSession();
            DefenderHandle guard = DefenderHandle.ForGuard("guard-1");
            session.RegisterOrUpdateMaxHp(guard, 100f);
            session.ApplyDamage(guard, 100f);
            Assert.IsTrue(session.IsDown(guard));

            session.SetMaxHp(guard, 500f);
            Assert.IsTrue(session.TryGetHealth(guard, out GateDefenseSession.HealthSnapshot downHealth));
            Assert.AreEqual(0f, downHealth.CurrentHp, 0.0001f);
            Assert.AreEqual(500f, downHealth.MaxHp, 0.0001f);
            Assert.IsTrue(downHealth.IsDown);

            session.Tick(5f);
            Assert.IsFalse(session.IsDown(guard));
            Assert.AreEqual(500f, GetCurrentHp(session, guard), 0.0001f);

            session.Reset();
            Assert.IsFalse(session.IsAvailable(guard));
            Assert.IsFalse(session.TryGetHealth(guard, out _));
            Assert.AreEqual(0, CountHandles(session));
        }

        [Test]
        public void SessionSanitizesInvalidConfigurationAndMaxHp()
        {
            var session = new GateDefenseSession(
                healFractionPerSecond: float.NaN,
                healDelaySeconds: float.NaN,
                guardDownSeconds: float.NaN,
                bossDownSeconds: float.NegativeInfinity);
            DefenderHandle guard = DefenderHandle.ForGuard("guard-1");
            DefenderHandle boss = DefenderHandle.ForBoss("dragon");

            session.RegisterOrUpdateMaxHp(guard, float.NaN);
            session.RegisterOrUpdateMaxHp(boss, 100f);

            Assert.IsTrue(session.TryGetHealth(guard, out GateDefenseSession.HealthSnapshot guardHealth));
            Assert.AreEqual(0.01f, guardHealth.MaxHp, 0.0001f);
            Assert.AreEqual(0.01f, guardHealth.CurrentHp, 0.0001f);

            session.ApplyDamage(guard, 1f);
            Assert.IsTrue(session.IsDown(guard));
            session.Tick(0.009f);
            Assert.IsTrue(session.IsDown(guard));
            session.Tick(0.002f);
            Assert.IsFalse(session.IsDown(guard));
            Assert.AreEqual(0.01f, GetCurrentHp(session, guard), 0.0001f);

            session.ApplyDamage(boss, 50f);
            session.Tick(100f);
            Assert.AreEqual(50f, GetCurrentHp(session, boss), 0.0001f);

            var negativeHealing = new GateDefenseSession(-1f, -2f, -3f, -4f);
            DefenderHandle guarded = DefenderHandle.ForGuard("guard-2");
            negativeHealing.RegisterOrUpdateMaxHp(guarded, 100f);
            negativeHealing.ApplyDamage(guarded, 100f);
            Assert.IsTrue(negativeHealing.IsDown(guarded));
            negativeHealing.Tick(0.01f);
            Assert.IsFalse(negativeHealing.IsDown(guarded));
        }

        private static float GetCurrentHp(GateDefenseSession session, DefenderHandle handle)
        {
            Assert.IsTrue(session.TryGetHealth(handle, out GateDefenseSession.HealthSnapshot snapshot));
            return snapshot.CurrentHp;
        }

        private static int CountHandles(GateDefenseSession session)
        {
            int count = 0;
            foreach (DefenderHandle handle in session.Handles)
            {
                count++;
            }

            return count;
        }

        [Test]
        public void ClanDamageScalingClampsLevelsAndBonusValues()
        {
            Assert.AreEqual(1f, ClanCombatScaling.DamageMultiplier(1), 0.0001f);
            Assert.AreEqual(1.2f, ClanCombatScaling.DamageMultiplier(2), 0.0001f);
            Assert.AreEqual(1.4f, ClanCombatScaling.DamageMultiplier(3), 0.0001f);
            Assert.AreEqual(1f, ClanCombatScaling.DamageMultiplier(0), 0.0001f);
            Assert.AreEqual(1f, ClanCombatScaling.DamageMultiplier(-5), 0.0001f);
            Assert.AreEqual(1.4f, ClanCombatScaling.DamageMultiplier(4), 0.0001f);
            Assert.AreEqual(1.4f, ClanCombatScaling.DamageMultiplier(100), 0.0001f);

            Assert.AreEqual(20f, ClanCombatScaling.ScaleDamage(20f, 1), 0.0001f);
            Assert.AreEqual(24f, ClanCombatScaling.ScaleDamage(20f, 2), 0.0001f);
            Assert.AreEqual(28f, ClanCombatScaling.ScaleDamage(20f, 3), 0.0001f);
            Assert.AreEqual(39.2f, ClanCombatScaling.ScaleDamage(28f, 99), 0.0001f);
            Assert.AreEqual(0f, ClanCombatScaling.ScaleDamage(-20f, 3), 0.0001f);
            Assert.AreEqual(0f, ClanCombatScaling.ScaleDamage(float.NaN, 3), 0.0001f);
            Assert.AreEqual(0f, ClanCombatScaling.ScaleDamage(float.PositiveInfinity, 3), 0.0001f);
        }

        [Test]
        public void ClanDefenderHealthScalingUsesDefaultAndCustomBonus()
        {
            Assert.AreEqual(1f, ClanCombatScaling.DefenderHealthMultiplier(1), 0.0001f);
            Assert.AreEqual(1.2f, ClanCombatScaling.DefenderHealthMultiplier(2), 0.0001f);
            Assert.AreEqual(1.4f, ClanCombatScaling.DefenderHealthMultiplier(3), 0.0001f);
            Assert.AreEqual(1f, ClanCombatScaling.DefenderHealthMultiplier(0), 0.0001f);
            Assert.AreEqual(1.4f, ClanCombatScaling.DefenderHealthMultiplier(10), 0.0001f);
            Assert.AreEqual(1.5f, ClanCombatScaling.DefenderHealthMultiplier(2, 0.5f), 0.0001f);
            Assert.AreEqual(1f, ClanCombatScaling.DefenderHealthMultiplier(3, -0.5f), 0.0001f);
            Assert.AreEqual(1f, ClanCombatScaling.DefenderHealthMultiplier(3, float.NaN), 0.0001f);

            Assert.AreEqual(100f, ClanCombatScaling.ScaleDefenderHealth(100f, 1), 0.0001f);
            Assert.AreEqual(120f, ClanCombatScaling.ScaleDefenderHealth(100f, 2), 0.0001f);
            Assert.AreEqual(140f, ClanCombatScaling.ScaleDefenderHealth(100f, 3), 0.0001f);
            Assert.AreEqual(300f, ClanCombatScaling.ScaleDefenderHealth(200f, 2, 0.5f), 0.0001f);
            Assert.AreEqual(0.014f, ClanCombatScaling.ScaleDefenderHealth(0f, 3), 0.0001f);
            Assert.AreEqual(0.014f, ClanCombatScaling.ScaleDefenderHealth(-50f, 3), 0.0001f);
            Assert.AreEqual(0.01f, ClanCombatScaling.ScaleDefenderHealth(float.NaN, 1), 0.0001f);
        }
    }
}
