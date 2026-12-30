using System;
using System.Collections.Generic;
using System.Linq;
using HacKey.Core;
using Xunit;

namespace HacKey.Tests
{
    /// <summary>
    /// Random settings and random key streams. Whatever happens: no exception, and an app that saw a key
    /// go down also sees it come up, and never sees the release of a key it did not see pressed.
    /// HACKEY_FUZZ_SEED and HACKEY_FUZZ_ROUNDS pick other sets.
    /// </summary>
    public class FuzzTests
    {
        private static readonly int[] Keys =
        {
            'A', 'S', 'D', 'F', 'J', 'K', 'L', 'I', 'H', 'W', 'Q', 'Z', '1', '0',
            Vk.Return, Vk.Escape, Vk.Back, Vk.Tab, Vk.Space, 0xBA, 0xDE, 0x25, 0x26, 0x70,
            Vk.LShift, Vk.RShift, Vk.LControl, Vk.RControl, Vk.LAlt, Vk.RAlt, 0x5B, Vk.CapsLock,
        };

        private static int Env(string name, int fallback)
        {
            int value;
            return int.TryParse(Environment.GetEnvironmentVariable(name), out value) ? value : fallback;
        }

        private static Settings Random_(Random random)
        {
            var s = new Settings();
            Func<bool> coin = () => random.Next(2) == 0;
            s.LabelsOnlyMode = coin(); s.ReturnToClick = coin(); s.ContinuousMode = coin();
            s.ScrollModeEnabled = coin(); s.OptionTapClick = coin();
            s.TypingScrollEnabled = coin(); s.ArrowLayerEnabled = coin();
            s.CapsLockAsOption = random.Next(3) == 0;
            s.CapsLockTogglesArrows = !s.CapsLockAsOption && random.Next(3) == 0;
            s.TypingScrollHold = (ScrollHold)random.Next(Enum.GetValues(typeof(ScrollHold)).Length);
            s.ArrowHold = (ArrowHold)random.Next(Enum.GetValues(typeof(ArrowHold)).Length);
            s.ArrowKeys = (KeySet)random.Next(3); s.TypingScrollKeys = (KeySet)random.Next(3);
            return s;
        }

        [Fact]
        public void RandomKeyStreamsNeverStrandAKeyInAnApp()
        {
            int first = Env("HACKEY_FUZZ_SEED", 1), rounds = Env("HACKEY_FUZZ_ROUNDS", 3000);
            for (int seed = first; seed < first + rounds; seed++) Run(seed);
        }

        private static void Run(int seed)
        {
            var random = new Random(seed);
            var session = new Session(Random_(random));
            var router = new Router(session);
            var held = new HashSet<int>();
            var seenByApp = new HashSet<int>();
            var trail = new List<string>();
            double time = 0;

            Action<int, bool> send = (vk, down) =>
            {
                time += random.Next(4) == 0 ? 1.0 : 0.05;
                var outcome = router.Key(vk, 0, down, time);
                trail.Add((down ? "+" : "-") + vk.ToString("X2") + (outcome.Swallow ? "x" : ""));
                if (outcome.NewSettings != null) session.Settings = outcome.NewSettings;
                if (outcome.Effects.Any(e => e.Kind == EffectKind.Scan || e.Kind == EffectKind.Rescan) && random.Next(4) != 0)
                    session.Load(Items(random));
                if (down) held.Add(vk); else held.Remove(vk);
                // What reaches the app. A replaced Alt release still releases Alt there.
                bool reaches = !outcome.Swallow || !down && outcome.ReleaseModifier == vk;
                if (!reaches) return;
                if (down) seenByApp.Add(vk);
                else
                {
                    Assert.True(seenByApp.Remove(vk), "seed " + seed + ": the app got a release it never saw pressed: " + Tail(trail));
                }
            };

            for (int step = 0; step < 200; step++)
            {
                if (random.Next(50) == 0 && session.Mode != Mode.Idle) session.Deactivate();
                if (held.Count > 0 && (held.Count > 3 || random.Next(2) == 0)) send(held.ElementAt(random.Next(held.Count)), false);
                else
                {
                    var vk = Keys[random.Next(Keys.Length)];
                    send(vk, true); // a held key sends this again: auto-repeat
                }
            }
            foreach (var vk in held.ToList()) send(vk, false);
            Assert.True(seenByApp.Count == 0, "seed " + seed + ": stuck in the app: " + string.Join(",", seenByApp.Select(k => k.ToString("X2"))) + " after " + Tail(trail));
            send(Vk.Escape, true);
            send(Vk.Escape, false);
            Assert.True(session.Mode == Mode.Idle, "seed " + seed + ": Esc did not leave: " + Tail(trail));
        }

        private static string Tail(List<string> trail) { return string.Join(" ", trail.Skip(Math.Max(0, trail.Count - 40))); }

        private static List<Item> Items(Random random)
        {
            var names = new[] { "Alpha", "Bravo", "Downloads", "Address bar", "", "Save", "Save As" };
            var roles = new[] { "Button", "Edit", "MenuItem", "ListItem" };
            var labels = Labels.Letters(random.Next(0, 40));
            return labels.Select(l => new Item(names[random.Next(names.Length)], roles[random.Next(roles.Length)], l)).ToList();
        }
    }
}

namespace HacKey.Tests
{
    using System;
    using System.Linq;
    using HacKey.Core;
    using Xunit;

    public class DamagedInputTests
    {
        private static readonly string[] Pieces = { "{", "}", "[", "]", "\"", ":", ",", "\\", "u", "-", "+", "e", ".", "9", "99999999999999999999", "1e999", "null", "true", "nul", " ", "\0", "\uD800", "é" };

        private static string Damage(Random random, string text)
        {
            for (int n = random.Next(1, 6); n > 0; n--)
            {
                int at = random.Next(text.Length + 1), length = Math.Min(random.Next(8), text.Length - at);
                switch (random.Next(4))
                {
                    case 0: text = text.Remove(at, length); break;
                    case 1: text = text.Insert(at, Pieces[random.Next(Pieces.Length)]); break;
                    case 2: text = text.Remove(at, length).Insert(at, Pieces[random.Next(Pieces.Length)]); break;
                    default: text = text.Substring(0, at); break;
                }
            }
            return text;
        }

        /// <summary>Whatever a settings file or the release feed holds, reading it either works or says it is malformed.</summary>
        [Fact] public void DamagedSettingsAndFeedsNeverCrashTheReader()
        {
            var settings = new Settings().ToJson();
            var feed = "[{\"tag_name\":\"win-v9.9.9\",\"draft\":false,\"assets\":[{\"name\":\"HacKey-Windows-9.9.9.zip\",\"browser_download_url\":\"https://x/y.zip\"}]}]";
            var deep = new string('[', 100000);
            foreach (var text in new[] { "", "null", "[]", "{}", "\"", deep, "{\"a\":" + deep })
            {
                Read(text, () => Settings.FromJson(text));
                Read(text, () => Releases.Pick(text, "1.0.0"));
            }
            for (int seed = 1; seed <= 20000; seed++)
            {
                var random = new Random(seed);
                var a = Damage(random, settings);
                var b = Damage(random, feed);
                Read("seed " + seed + ": " + a, () => Settings.FromJson(a));
                Read("seed " + seed + ": " + b, () => Releases.Pick(b, "1.0.0"));
            }
        }

        private static void Read(string what, Action read)
        {
            try { read(); }
            catch (FormatException) { }
            catch (Exception error) { Assert.Fail(error.GetType().Name + " for " + what.Substring(0, Math.Min(what.Length, 600))); }
        }
    }
}
