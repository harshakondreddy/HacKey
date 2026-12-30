using System;
using System.Collections.Generic;
using System.Linq;
using HacKey.Core;
using Xunit;

namespace HacKey.Tests
{
    /// <summary>Every choice the panel offers for scrolling and arrows, together, pressed key by key.</summary>
    public class MatrixTests
    {
        private static readonly Dictionary<Mods, int> KeyFor = new Dictionary<Mods, int>
            { { Mods.Ctrl, Vk.LControl }, { Mods.Shift, Vk.LShift }, { Mods.Alt, Vk.LAlt }, { Mods.Win, 0x5B } };

        private static Outcome Press(Router router, Mods mods, int code, ref double time)
        {
            var keys = KeyFor.Where(p => (mods & p.Key) != 0).Select(p => p.Value).ToList();
            foreach (var key in keys) router.Key(key, 0, true, time += 0.01);
            var down = router.Key(code, 0, true, time += 0.01);
            var up = router.Key(code, 0, false, time += 0.01);
            foreach (var key in keys) router.Key(key, 0, false, time += 1);
            Assert.Equal(down.Swallow, up.Swallow);
            return down;
        }

        [Fact] public void EveryHoldAndLetterChoiceDoesWhatThePanelSays()
        {
            var presets = new[] { ScrollHold.CtrlAlt, ScrollHold.AltShift, ScrollHold.AltWin, ScrollHold.CtrlWin };
            var sets = (KeySet[])Enum.GetValues(typeof(KeySet));
            var arrows = new[] { Vk.Up, Vk.Left, Vk.Down, Vk.Right };
            var wheel = new[] { new[] { 0, 1 }, new[] { 1, 0 }, new[] { 0, -1 }, new[] { -1, 0 } };
            double time = 0;
            foreach (bool scrolling in new[] { false, true })
                foreach (var scrollHold in presets)
                    foreach (var scrollKeys in sets)
                        foreach (var arrowHold in (ArrowHold[])Enum.GetValues(typeof(ArrowHold)))
                            foreach (var arrowKeys in sets)
                            {
                                var settings = new Settings
                                {
                                    ArrowLayerEnabled = true, ArrowHold = arrowHold, ArrowKeys = arrowKeys,
                                    TypingScrollEnabled = scrolling, TypingScrollHold = scrollHold, TypingScrollKeys = scrollKeys,
                                    // Out of the way: clashes with these are tested on their own.
                                    ClickPrimary = new KeyCombo(0x70, Mods.Ctrl), ClickSecondary = new KeyCombo(0x70, Mods.Ctrl),
                                };
                                var router = new Router(new Session(settings));
                                var what = (scrolling ? scrollHold + "+" + scrollKeys : "no scroll") + ", " + arrowHold + "+" + arrowKeys;
                                var taken = new List<string>();
                                for (int direction = 0; direction < 4; direction++)
                                {
                                    var letter = arrowKeys.Letters()[direction];
                                    var outcome = Press(router, arrowHold.Modifier(), char.ToUpperInvariant(letter[0]), ref time);
                                    var scrolled = outcome.Effects.Where(e => e.Kind == EffectKind.Scroll).ToList();
                                    if (scrolled.Count > 0) { Assert.Null(outcome.Send); taken.Add(letter); }
                                    else Assert.True(outcome.Send != null && outcome.Send.Code == arrows[direction] && outcome.Swallow, what + ": no arrow for " + letter);
                                    // With Shift (select) or Ctrl (jump) added it may be a scroll combination.
                                    foreach (var extra in new[] { Mods.Shift, Mods.Ctrl, Mods.Alt, Mods.Win })
                                    {
                                        var more = Press(router, arrowHold.Modifier() | extra, char.ToUpperInvariant(letter[0]), ref time);
                                        if (more.Effects.Any(e => e.Kind == EffectKind.Scroll)) { if (!taken.Contains(letter)) taken.Add(letter); }
                                        else Assert.True(more.Send != null && more.Swallow, what + ": " + extra + " with " + letter + " did nothing");
                                    }
                                    if (!scrolling) continue;
                                    var scrollLetter = scrollKeys.Letters()[direction];
                                    var step = Press(router, scrollHold.Modifiers(), char.ToUpperInvariant(scrollLetter[0]), ref time)
                                        .Effects.Single(e => e.Kind == EffectKind.Scroll);
                                    Assert.True(Math.Sign(step.Dx) == wheel[direction][0] && Math.Sign(step.Dy) == wheel[direction][1], what + ": wrong way for " + scrollLetter);
                                }
                                // The panel lists exactly the arrow letters that scrolling has taken over.
                                Assert.True(taken.OrderBy(x => x).SequenceEqual(settings.ArrowKeysTakenByScroll.OrderBy(x => x)),
                                    what + ": took " + string.Join("", taken) + ", says " + string.Join("", settings.ArrowKeysTakenByScroll));
                            }
        }
    }
}
