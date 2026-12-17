using System;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class M6Ui08DomainTests
    {
        [Test]
        public void DefaultRoomName_FormatsDisplayNameTruncatesUnicodeCleanlyAndFallsBack()
        {
            Assert.That(AuthInputValidator.FormatDefaultRoomName("xuanviet"), Is.EqualTo("xuanviet's room"));
            Assert.That(AuthInputValidator.FormatDefaultRoomName("Guest123"), Is.EqualTo("Guest123's room"));
            Assert.That(AuthInputValidator.FormatDefaultRoomName("  Mint Bean  "), Is.EqualTo("Mint Bean's room"));
            Assert.That(AuthInputValidator.FormatDefaultRoomName(""), Is.EqualTo("Player's room"));
            Assert.That(AuthInputValidator.FormatDefaultRoomName("   \t\r\n  "), Is.EqualTo("Player's room"));
            Assert.That(AuthInputValidator.FormatDefaultRoomName(null), Is.EqualTo("Player's room"));

            // Long name > 25 scalars must truncate cleanly without clipping "'s room" or breaking surrogate pairs.
            var longName = "VeryLongPlayerDisplayNameWithExtraChars";
            var formatted = AuthInputValidator.FormatDefaultRoomName(longName);
            Assert.That(formatted, Does.EndWith("'s room"));
            Assert.That(AuthInputValidator.ValidateRoomName(formatted), Is.Empty);

            var unicodeName = "Xuân Việt 🎮" + new string('A', 22);
            var formattedUnicode = AuthInputValidator.FormatDefaultRoomName(unicodeName);
            Assert.That(formattedUnicode, Does.EndWith("'s room"));
            Assert.That(AuthInputValidator.ValidateRoomName(formattedUnicode), Is.Empty);
        }

        [Test]
        public void BallisticsSolveThrowVelocity_HitsCloseMidLongElevatedLowerAndClampsUnreachable()
        {
            var origin = new BallisticPoint(0.42, 1.25, 0.65);
            var cases = new[]
            {
                (name: "Close", target: new BallisticPoint(0.0, 1.0, 2.2), speed: 10.0),
                (name: "Mid", target: new BallisticPoint(-1.2, 1.1, 8.5), speed: 12.0),
                (name: "LongCharged", target: new BallisticPoint(2.5, 1.3, 18.0), speed: 18.0),
                (name: "Elevated", target: new BallisticPoint(0.0, 4.2, 7.5), speed: 15.0),
                (name: "Lower", target: new BallisticPoint(1.0, -1.5, 9.0), speed: 10.0),
                (name: "SprintThrow", target: new BallisticPoint(-0.5, 1.5, 14.0), speed: SprintRules.ThrowSpeed(true)),
            };

            foreach (var c in cases)
            {
                var ok = Ballistics.SolveThrowVelocity(origin, c.target, c.speed, Ballistics.ThrowGravity, 0, 1, SprintRules.ThrowUpwardSpeed, out var v);
                Assert.That(ok, Is.True, c.name);
                var dx = c.target.X - origin.X;
                var dz = c.target.Z - origin.Z;
                var h = Math.Sqrt(dx * dx + dz * dz);
                var t = h / c.speed;
                var px = origin.X + v.X * t;
                var py = origin.Y + v.Y * t - 0.5 * Ballistics.ThrowGravity * t * t;
                var pz = origin.Z + v.Z * t;
                var err = Math.Sqrt((px - c.target.X) * (px - c.target.X) + (py - c.target.Y) * (py - c.target.Y) + (pz - c.target.Z) * (pz - c.target.Z));
                Assert.That(err, Is.LessThan(0.001), $"{c.name} ballistic error {err:F4}m");
            }

            // Extreme unreachable target must clamp vertical speed cleanly without NaN/Infinity.
            Assert.That(Ballistics.SolveThrowVelocity(origin, new BallisticPoint(0.42, 25.0, 0.75), 10.0, Ballistics.ThrowGravity, 0, 1, 3.5, out var clamped), Is.True);
            Assert.That(clamped.Y, Is.LessThanOrEqualTo(Ballistics.MaxThrowVerticalSpeed));
            Assert.That(Ballistics.Finite(clamped.X) && Ballistics.Finite(clamped.Y) && Ballistics.Finite(clamped.Z), Is.True);

            // Non-finite inputs must fail closed.
            Assert.That(Ballistics.SolveThrowVelocity(origin, new BallisticPoint(double.NaN, 1, 5), 10.0, Ballistics.ThrowGravity, 0, 1, 3.5, out _), Is.False);
            Assert.That(Ballistics.SolveThrowVelocity(origin, new BallisticPoint(0, 1, 5), 0, Ballistics.ThrowGravity, 0, 1, 3.5, out _), Is.False);
        }
    }
}
