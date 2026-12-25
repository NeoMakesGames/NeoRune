using System;
using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    public partial class ModEncounter
    {
        void Message(NetMessage message)
        {
            if (net == null || !net.Players.Contains(message.From) || message.Value.Length > 3000) return;
            if (message.Key == "nr2.request" && IsHost && Ready)
            {
                if (message.Value == "stop") { Stop(); return; }
                var request = message.Value.Split('|');
                if (request.Length == 6 && request[0] == "start" && Maps.ContentName(request[1]) && CombatWire.Position(request[2], request[3], request[4]) && CombatWire.Number(request[5]) && Math.Abs(double.Parse(request[5])) <= 36000)
                    Start(request[1], CombatWire.Vector(request[2], request[3], request[4]), (float)double.Parse(request[5]));
                return;
            }
            if (message.Key == "nr2.error" && IsHost && message.Value == Epoch) { Problem = "A peer could not load matching map content"; Stop(); return; }
            if (Map == null) return;
            if (message.Key == "nr2.input" && IsHost && PeersLoaded()) AcceptInput(message.From, message.Value);
            else if (message.Key == "nr2.pose" && message.From == net.Leader) ApplyPose(message.Value);
        }
        void State(NetMessage message)
        {
            if (net == null || message.From != net.Leader) return;
            if (message.Key == "nr2.active") { Activate(message.Value); return; }
            if (Map == null) return;
            if (message.Key == "nr2.complete" && message.Value == Epoch) { MarkCleared(); return; }
            if (message.Key.StartsWith("nr2.kill."))
            {
                var index = message.Key.Substring(9);
                if (CombatWire.Integer(index)) ClaimKill(int.Parse(index), message.Value);
            }
        }
        void Peers(NetMessage message) { if (Map != null) ReconcilePlayers(); }
        void UpdateAuthority()
        {
            var leader = net != null ? net.Leader : Me;
            if (leader == authority) return;
            authority = leader; snapshot = 0;
            foreach (var enemy in enemies) { enemy.LastSnapshot = -1; enemy.Authority(IsHost); }
            foreach (var player in players) { player.Value.LastSnapshot = -1; player.Value.Authority(IsHost); }
            if (IsHost)
            {
                term = $"{Epoch}|{CombatWire.Encode(authority)}|{UKismetMathLibrary.RandomInteger(2147483647)}";
                if (net != null) net.SetState("nr2.term", term);
            }
            else { term = net != null ? net.State("nr2.term") : ""; if (players.TryGetValue(Me, out var local)) local.Predict(); }
            // Stored death certificates prevent resurrection after a host change or late join.
            if (net != null)
                for (int i = 0; i < enemies.Count; i++) ClaimKill(i, net.State("nr2.kill." + i));
            nextSnapshot = 0; nextCheckpoint = 0;
        }
        void LocalInput(float dt)
        {
            if (view == null || Map == null || Map.Data == null || !players.TryGetValue(Me, out var body)) return;
            double x = view.MoveX(); double y = view.MoveY();
            if (!IsHost)
            {
                if (view.Dodge() && now >= body.NextDash && body.Health > 0) { body.NextDash = now + 2; body.DashUntil = now + .18; }
                body.Step(x, y, Map.Data.PlayerStats[2] * (now < body.DashUntil ? 3 : 1), dt);
                var at = body.K2_GetActorLocation();
                double difference = CombatWire.Distance(at, body.Desired);
                if (difference > 60 || (x == 0 && y == 0 && difference > 3))
                {
                    at.X += (body.Desired.X - at.X) * .3; at.Y += (body.Desired.Y - at.Y) * .3; at.Z += (body.Desired.Z - at.Z) * .3;
                    body.K2_SetActorLocation(at, false, out _, true);
                }
            }
            if (now < nextInput) return;
            nextInput = now + .025;
            serial++; if (serial > 900000000) { Stop(); return; }
            var payload = $"{Epoch}|{CombatWire.Encode(term)}|{serial}|{x}|{y}|{(view.Attack() ? "1" : "0")}|{(view.Dodge() ? "1" : "0")}";
            if (IsHost) AcceptInput(Me, payload); else net?.Send("nr2.input", payload);
        }
        void AcceptInput(string player, string value)
        {
            if (!players.TryGetValue(player, out var body) || !CombatWire.Input(Epoch, term, value, body.LastInputSequence)) return;
            var p = value.Split('|');
            int sequence = int.Parse(p[2]);
            double x = double.Parse(p[3]); double y = double.Parse(p[4]);
            body.LastInputSequence = sequence; body.LastInput = now; body.MoveX = x; body.MoveY = y; body.AttackPressed = p[5] == "1";
            if (p[6] == "1" && body.Health > 0 && now >= body.NextDash)
            { body.NextDash = now + 2; body.DashUntil = now + .18; }
        }
        string Pose(string kind, string id, CombatBody body)
        {
            var at = body.K2_GetActorLocation();
            snapshot++;
            double cooldown = Math.Max(0, body.LastAttack - now);
            double respawn = Math.Max(0, body.RespawnAt - now);
            double dash = Math.Max(0, body.DashUntil - now); double nextDash = Math.Max(0, body.NextDash - now);
            return $"{Epoch}|{CombatWire.Encode(term)}|{snapshot}|{kind}|{CombatWire.Encode(id)}|{at.X}|{at.Y}|{at.Z}|{body.Health}|{body.Phase}|{cooldown}|{respawn}|{body.K2_GetActorRotation().Yaw}|{dash}|{nextDash}";
        }
        void SendPoses(bool checkpoint)
        {
            // Nothing to replicate while alone. A joining peer receives fresh poses/checkpoints next tick.
            if (net == null || Map == null || !IsHost || net.Players.Count == 0) return;
            for (int i = 0; i < enemies.Count; i++)
            {
                var value = Pose("E", i.ToString(), enemies[i]);
                if (checkpoint) net.SetState("nr2.e." + i, value); else net.Send("nr2.pose", value);
            }
            foreach (var pair in players)
            {
                var value = Pose("P", pair.Key, pair.Value);
                if (checkpoint) net.SetState("nr2.p." + CombatWire.Encode(pair.Key), value); else net.Send("nr2.pose", value);
            }
        }
        void ApplyPose(string value)
        {
            if (Map == null || (IsHost && !restoring) || net == null || Map.Data == null) return;
            var p = value.Split('|');
            var expectedTerm = net.State("nr2.term");
            if (p.Length != 15 || p[0] != Epoch || CombatWire.Decode(p[1]) != expectedTerm || !CombatWire.Integer(p[2]) ||
                !CombatWire.Position(p[5], p[6], p[7]) || !CombatWire.Number(p[8]) || !CombatWire.Integer(p[9]) || !CombatWire.Number(p[10]) || !CombatWire.Number(p[11]) || !CombatWire.Number(p[12]) || Math.Abs(double.Parse(p[12])) > 360 || !CombatWire.Number(p[13]) || !CombatWire.Number(p[14])) return;
            if (term != expectedTerm)
            {
                term = expectedTerm;
                foreach (var enemy in enemies) enemy.LastSnapshot = -1;
                foreach (var player in players) player.Value.LastSnapshot = -1;
            }
            CombatBody? body = null;
            var id = CombatWire.Decode(p[4]);
            if (p[3] == "E" && CombatWire.Integer(id)) { int index = int.Parse(id); if (index < enemies.Count) body = enemies[index]; }
            else if (p[3] == "P" && players.TryGetValue(id, out var player)) body = player;
            if (body == null) return;
            int sequence = int.Parse(p[2]); int phase = int.Parse(p[9]);
            float health = (float)double.Parse(p[8]); double cooldown = double.Parse(p[10]); double respawn = double.Parse(p[11]);
            double dash = double.Parse(p[13]); double nextDash = double.Parse(p[14]);
            if (dash < 0 || dash > .25 || nextDash < 0 || nextDash > 2.1) return;
            if (sequence <= body.LastSnapshot || phase > 3 || health < 0 || health > body.MaxHealth || cooldown < 0 || cooldown > 61 || respawn < 0 || respawn > 5) return;
            if (p[3] == "E" && body.Health <= 0 && net.State("nr2.kill." + id).StartsWith(Epoch + "|")) { health = 0; phase = 3; }
            body.LastSnapshot = sequence; body.Health = health; body.Phase = phase;
            body.LastAttack = now + cooldown; body.RespawnAt = now + respawn; body.DashUntil = now + dash; body.NextDash = now + nextDash;
            body.Desired = CombatWire.Vector(p[5], p[6], p[7]);
            body.DesiredYaw = double.Parse(p[12]);
            if (restoring) { body.Reposition(body.Desired); body.K2_SetActorRotation(new FRotator { Yaw = body.DesiredYaw }, true); }
            else if (body.Predicted && phase == 2) body.K2_SetActorRotation(new FRotator { Yaw = body.DesiredYaw }, true);
        }
        void ClaimKill(int index, string certificate)
        {
            if (index < 0 || index >= enemies.Count || Map == null || Map.Data == null) return;
            var p = certificate.Split('|');
            if (p.Length != 3 || p[0] != Epoch || p[1] != Map.Data.Info[2]) return;
            var enemy = enemies[index]; enemy.Health = 0; enemy.Phase = 3;
            bool eligible = false;
            foreach (var player in p[2].Split(',')) if (CombatWire.Decode(player) == Me) eligible = true;
            if (!eligible || enemy.Enemy == null) return;
            for (int r = 0; r < enemy.Enemy.Rewards.Count; r++)
                InventoryRewards.Request(this, $"{Epoch}/{index}/{r}/{Me}", enemy.Enemy.Rewards[r]);
        }
    }
}
