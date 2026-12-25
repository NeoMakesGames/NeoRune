using System;
using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    public partial class ModEncounter
    {
        void HostStep(float dt)
        {
            if (Map == null || Map.Data == null) return;
            var stats = Map.Data.PlayerStats;
            foreach (var pair in players)
            {
                var player = pair.Value;
                if (player.Health <= 0)
                {
                    if (player.RespawnAt > 0 && now >= player.RespawnAt)
                    { player.Health = player.MaxHealth; player.Phase = 0; player.RespawnAt = 0; player.Reposition(Map.EntryPoint()); }
                    continue;
                }
                if (now > player.AttackUntil && player.Phase == 2) player.Phase = 0;
                if (now - player.LastInput > .5) { player.MoveX = 0; player.MoveY = 0; player.AttackPressed = false; }
                player.Step(player.MoveX, player.MoveY, stats[2] * (now < player.DashUntil ? 3 : 1), dt);
                if (player.AttackPressed && now >= player.LastAttack)
                {
                    player.LastAttack = now + stats[4]; player.AttackUntil = now + .18; player.Phase = 2;
                    CombatBody? target = null; double nearest = stats[3];
                    foreach (var enemy in enemies)
                    {
                        if (enemy.Health <= 0) continue;
                        double distance = CombatWire.Distance(player.K2_GetActorLocation(), enemy.K2_GetActorLocation());
                        if (distance < nearest && CombatWire.Clear(this, player, enemy)) { nearest = distance; target = enemy; }
                    }
                    if (target != null)
                    {
                        Face(player, target);
                        target.Health = Math.Max(0, target.Health - stats[1]);
                        if (target.Health <= 0) Defeated(target);
                    }
                }
                if (player.K2_GetActorLocation().Z < Map.EntryPoint().Z - 1500) Down(player);
            }
            foreach (var enemy in enemies) StepEnemy(enemy, dt);
            bool alive = false; foreach (var enemy in enemies) if (enemy.Health > 0) alive = true;
            if (now >= nextSnapshot) { nextSnapshot = now + .05; SendPoses(false); }
            if (now >= nextCheckpoint) { nextCheckpoint = now + 1; SendPoses(true); }
            // User callbacks can stop or replace the encounter. Deliver them outside collection iteration.
            var currentMap = Map; var currentEpoch = Epoch;
            while (defeatNotifications.Count > 0)
            {
                LastDefeatedEnemy = defeatNotifications[0]; defeatNotifications.RemoveAt(0);
                EnemyDefeated();
                if (Map != currentMap || Epoch != currentEpoch) return;
            }
            if (!Completed && enemies.Count > 0 && !alive)
            {
                if (net != null) net.SetState("nr2.complete", Epoch);
                if (Map == currentMap && Epoch == currentEpoch) MarkCleared();
            }
        }
        void Face(CombatBody a, CombatBody b)
        {
            var here = a.K2_GetActorLocation(); var there = b.K2_GetActorLocation();
            a.K2_SetActorRotation(new FRotator { Yaw = Math.Atan2(there.Y - here.Y, there.X - here.X) * 180 / Math.PI }, true);
        }
        void Down(CombatBody player)
        {
            if (player.Health <= 0 && player.RespawnAt > 0) return;
            player.Health = 0; player.Phase = 3; player.RespawnAt = now + 5; player.AttackPressed = false;
        }
        void StepEnemy(CombatBody enemy, float dt)
        {
            if (enemy.Health <= 0 || enemy.Enemy == null || Map == null) return;
            if (enemy.K2_GetActorLocation().Z < Map.EntryPoint().Z - 1500) { enemy.Health = 0; Defeated(enemy); return; }
            var stats = enemy.Enemy.Stats;
            enemy.Step(0, 0, stats[1], dt);
            if (enemy.AttackTarget != null)
            {
                if (now < enemy.AttackUntil) return;
                var victim = enemy.AttackTarget;
                enemy.AttackTarget = null; enemy.Phase = 0;
                if (UKismetSystemLibrary.IsValid(victim) && victim.Health > 0 && now >= victim.DashUntil &&
                    CombatWire.Distance(enemy.K2_GetActorLocation(), victim.K2_GetActorLocation()) <= stats[3] && CombatWire.Clear(this, enemy, victim))
                {
                    Face(enemy, victim);
                    victim.Health = Math.Max(0, victim.Health - stats[2]);
                    if (victim.Health <= 0) Down(victim);
                }
            }
            CombatBody? target = null; double nearest = stats[4];
            foreach (var pair in players)
            {
                if (pair.Value.Health <= 0) continue;
                double distance = CombatWire.Distance(enemy.K2_GetActorLocation(), pair.Value.K2_GetActorLocation());
                if (distance < nearest) { nearest = distance; target = pair.Value; }
            }
            if (target == null) { enemy.Phase = 0; return; }
            if (nearest <= stats[3] && CombatWire.Clear(this, enemy, target))
            {
                enemy.Phase = 0; Face(enemy, target);
                if (now >= enemy.LastAttack)
                { enemy.Phase = 2; enemy.AttackTarget = target; enemy.AttackUntil = now + .25; enemy.LastAttack = now + .25 + stats[5]; }
                return;
            }
            var goal = MapNavigation.Next(Map, enemy.K2_GetActorLocation(), target.K2_GetActorLocation());
            var position = enemy.K2_GetActorLocation();
            double x = goal.X - position.X; double y = goal.Y - position.Y;
            double length = Math.Sqrt(x * x + y * y);
            if (length > 1) enemy.Step(x / length, y / length, stats[1], dt); else enemy.Phase = 0;
        }
        void Defeated(CombatBody enemy)
        {
            if (Map == null || Map.Data == null) return;
            int index = enemies.IndexOf(enemy);
            if (index < 0) return;
            enemy.Phase = 3; enemy.AttackTarget = null;
            defeatNotifications.Add(Map.Data.SpawnIds[index]);
            var eligible = "";
            foreach (var pair in players) eligible += (eligible.Length == 0 ? "" : ",") + CombatWire.Encode(pair.Key);
            var certificate = Epoch + "|" + Map.Data.Info[2] + "|" + eligible;
            if (net != null) net.SetState("nr2.kill." + index, certificate); else ClaimKill(index, certificate);
        }
    }
}
