using System;
using System.Reflection;
using Hkmp;
using Hkmp.Networking.Packet;
using HollowConnect;
using UnityEngine;

internal static class HornetCoopTests {
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static Message Roundtrip(Message source) {
        var packet = new Packet();
        source.WriteData(packet);
        var decoded = new Message();
        decoded.ReadData(new Packet(packet.ToArray()));
        return decoded;
    }

    private static void ExpectInvalid(Message source, string caseName) {
        var packet = new Packet();
        source.WriteData(packet);
        var threw = false;
        try {
            new Message().ReadData(new Packet(packet.ToArray()));
        } catch (FormatException) {
            threw = true;
        }
        Check(threw, "Expected FormatException for invalid RemoteEntityHit: " + caseName);
    }

    internal static void Register(Action<string, Action> test) {
        test("Wire RemoteEntityHit roundtrips all fields and keeps other packet sizes unchanged", () => {
            var hit = new Message {
                Kind = Kind.RemoteEntityHit,
                Id = 3,
                Round = 7,
                Aux = 12,
                Session = "sess-1",
                Scene = "GG_Hornet_2",
                Value = 21,
                EntityId = 0x8000000000123455UL,
                AttackType = 0,
                Direction = 180f,
                Multiplier = 1.5f,
                MagnitudeMultiplier = 0.75f,
                IsExtraDamage = false
            };
            Check(hit.IsReliable, "RemoteEntityHit must be reliable");
            var decoded = Roundtrip(hit);
            Check(decoded.Kind == Kind.RemoteEntityHit, "Kind mismatch");
            Check(decoded.Id == 3 && decoded.Round == 7 && decoded.Aux == 12, "Header mismatch");
            Check(decoded.Session == "sess-1" && decoded.Scene == "GG_Hornet_2", "Scope mismatch");
            Check(decoded.Value == 21 && decoded.EntityId == 0x8000000000123455UL, "Damage/EntityId mismatch");
            Check(decoded.AttackType == 0 && Math.Abs(decoded.Direction - 180f) < 0.0001f, "AttackType/Direction mismatch");
            Check(Math.Abs(decoded.Multiplier - 1.5f) < 0.0001f && Math.Abs(decoded.MagnitudeMultiplier - 0.75f) < 0.0001f, "Multiplier mismatch");
            Check(!decoded.IsExtraDamage, "IsExtraDamage should be false");

            var extra = new Message {
                Kind = Kind.RemoteEntityHit,
                Scene = "GG_Radiance",
                Key = "e:1/Body#0/SubHitbox#0",
                Value = 5,
                EntityId = 1UL,
                AttackType = 2,
                Direction = 0f,
                Multiplier = 1f,
                MagnitudeMultiplier = 0f,
                IsExtraDamage = true
            };
            var decodedExtra = Roundtrip(extra);
            Check(decodedExtra.IsExtraDamage && decodedExtra.Value == 5 && decodedExtra.EntityId == 1UL &&
                decodedExtra.Key == "e:1/Body#0/SubHitbox#0", "Extra damage and part key roundtrip mismatch");

            // Ensure non-RemoteEntityHit packets do not serialize RemoteEntityHit fields.
            var down = new Message { Kind = Kind.Down, Scene = "GG_Hornet_2", Value = 1, EntityId = 999UL, AttackType = 7 };
            var decodedDown = Roundtrip(down);
            Check(decodedDown.EntityId == 0 && decodedDown.AttackType == 0, "Non-RemoteEntityHit must not carry RemoteEntityHit payload");
        });

        test("Wire RemoteEntityHit enforces strict bounds on read", () => {
            Message Valid() => new() {
                Kind = Kind.RemoteEntityHit,
                Scene = "GG_Radiance",
                Value = 20,
                EntityId = 17UL,
                AttackType = 0,
                Direction = 90f,
                Multiplier = 1f,
                MagnitudeMultiplier = 1f,
                IsExtraDamage = false
            };

            var m = Valid(); m.EntityId = 0; ExpectInvalid(m, "EntityId=0");
            m = Valid(); m.Value = 0; ExpectInvalid(m, "Value=0");
            m = Valid(); m.Value = -5; ExpectInvalid(m, "Value=-5");
            m = Valid(); m.Value = 1001; ExpectInvalid(m, "Value=1001");
            m = Valid(); m.AttackType = -1; ExpectInvalid(m, "AttackType=-1");
            m = Valid(); m.AttackType = 33; ExpectInvalid(m, "AttackType=33");
            m = Valid(); m.Direction = float.NaN; ExpectInvalid(m, "Direction=NaN");
            m = Valid(); m.Direction = float.PositiveInfinity; ExpectInvalid(m, "Direction=Inf");
            m = Valid(); m.Multiplier = -0.01f; ExpectInvalid(m, "Multiplier<0");
            m = Valid(); m.Multiplier = 20.01f; ExpectInvalid(m, "Multiplier>20");
            m = Valid(); m.Multiplier = float.NaN; ExpectInvalid(m, "Multiplier=NaN");
            m = Valid(); m.MagnitudeMultiplier = -0.01f; ExpectInvalid(m, "MagnitudeMultiplier<0");
            m = Valid(); m.MagnitudeMultiplier = 10.01f; ExpectInvalid(m, "MagnitudeMultiplier>10");
            m = Valid(); m.MagnitudeMultiplier = float.NegativeInfinity; ExpectInvalid(m, "MagnitudeMultiplier=-Inf");

            // Boundary values must pass.
            var minEdge = Valid(); minEdge.Value = 1; minEdge.AttackType = 0; minEdge.Multiplier = 0f; minEdge.MagnitudeMultiplier = 0f;
            Check(Roundtrip(minEdge).Value == 1, "Min boundary should pass");
            var maxEdge = Valid(); maxEdge.Value = 1000; maxEdge.AttackType = 32; maxEdge.Multiplier = 20f; maxEdge.MagnitudeMultiplier = 10f;
            Check(Roundtrip(maxEdge).Value == 1000, "Max boundary should pass");
        });

        test("CoopContext exposes exact Hornet reflection contract signatures", () => {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            var type = typeof(CoopContext);
            void ExpectField(string name, Type expected) {
                var field = type.GetField(name, flags);
                Check(field != null, "Missing CoopContext." + name);
                Check(field.FieldType == expected, "CoopContext." + name + " type mismatch: " + field.FieldType + " != " + expected);
            }
            ExpectField("ActiveLocalHero", typeof(Func<GameObject>));
            ExpectField("IsHornetActive", typeof(Func<bool>));
            ExpectField("IsHornetDead", typeof(Func<bool>));
            ExpectField("IsLocalHornetAttack", typeof(Func<GameObject, bool>));
            ExpectField("IsLocalHornetNailHit", typeof(Func<GameObject, bool>));
            ExpectField("TryInterceptLocalHeroDeath", typeof(Func<Vector3, Action, bool>));
            ExpectField("OnLocalHeroRevived", typeof(Action<Vector3>));
            ExpectField("SetLocalHeroHidden", typeof(Action<bool>));
            ExpectField("SetRemoteHeroHidden", typeof(Action<ushort, bool>));
            ExpectField("OnLocalHeroWarped", typeof(Action<Vector3>));
            ExpectField("TryForwardClientEntityHit", typeof(Func<GameObject, int, int, float, float, float, bool, bool>));
            ExpectField("IsHornetControlReady", typeof(Func<bool>));
            ExpectField("IsHornetOnGround", typeof(Func<bool>));
            ExpectField("SetLocalHeroControlLocked", typeof(Action<bool>));
            ExpectField("IsCoopHeroSwitchBlocked", typeof(Func<bool>));
            ExpectField("TryApplyLocalExtraDamage", typeof(Func<GameObject, int, bool>));
            ExpectField("ActiveLocalHeroGroundPosition", typeof(Func<Vector3?>));
        });
    }
}
