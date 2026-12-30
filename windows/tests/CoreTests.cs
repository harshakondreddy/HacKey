using System.IO;
using System.Linq;
using HacKey.Core;
using Xunit;

public class SessionTests
{
    static KeyPress Type(string key, Mods mods = Mods.None, int code = 0)
    {
        if (code == 0 && key.Length == 1 && char.IsLetter(key[0])) code = char.ToUpperInvariant(key[0]);
        return new KeyPress(key, code, mods);
    }
    static readonly KeyPress ClickKey = new KeyPress("k", Vk.K, Mods.Ctrl | Mods.Shift);
    static readonly KeyPress ScrollKey = new KeyPress("j", Vk.J, Mods.Ctrl | Mods.Shift);
    static readonly KeyPress Esc = new KeyPress("", Vk.Escape);
    static readonly KeyPress Enter = new KeyPress("", Vk.Return);
    static KeyPress Press(int code, Mods mods = Mods.None) => new KeyPress("", code, mods);

    static Session Clicking(string[] titles = null, string role = "Button", Settings settings = null)
    {
        titles = titles ?? new[] { "Save as", "Save", "Autosave", "Quit" };
        var session = new Session(settings);
        session.Handle(ClickKey);
        var labels = Labels.Letters(titles.Length);
        session.Load(titles.Select((t, i) => new Item(t, role, labels[i])));
        return session;
    }

    static Session Scrolling(int areas = 3, Settings settings = null)
    {
        settings = settings ?? new Settings();
        settings.ScrollModeEnabled = true;
        var session = new Session(settings);
        session.Handle(ScrollKey);
        session.Load(Labels.Digits(areas).Select(d => new Item("area", "ScrollArea", d)));
        return session;
    }

    static void TypeName(Session s, string name = "save as") { foreach (var c in name) s.Handle(Type(c.ToString())); }

        [Fact]
        public void TheFrenchMKeyIsSemicolonOnlyInItsShortcut()
        {
            var up = new KeyCombo(Vk.Semicolon, Mods.Alt);
            Assert.True(Vk.IsPhysicalSemicolon('M', 0x27, Mods.Alt, up));
            Assert.False(Vk.IsPhysicalSemicolon('M', 0x27, Mods.None, up));
            Assert.False(Vk.IsPhysicalSemicolon('M', 0x27, Mods.Ctrl, up));
            Assert.False(Vk.IsPhysicalSemicolon('M', 0x32, Mods.Alt, up)); // M where US has M
        }

        [Fact]
        public void PunctuationShortcutsFollowThePhysicalKey()
        {
            // German: the key where US has ';' types ö and is reported as OEM_3; "ü" (US '[') as OEM_1.
            Assert.Equal(0xBA, Vk.Physical(0xC0, 0x27));
            Assert.Equal(0xDB, Vk.Physical(0xBA, 0x1A));
            Assert.Equal(0xDE, Vk.Physical(0xDE, 0x28));
            // Letters keep their own code (AZERTY has M where US has ';'), as do keys with no scan code.
            Assert.Equal('M', Vk.Physical('M', 0x27));
            Assert.Equal(0xBA, Vk.Physical(0xBA, 0));
        }

    [Fact] public void IdleKeysPassThrough() => Assert.False(new Session().Handle(Type("a")).Consumed);

    [Fact] public void ActivationScansAndTogglesOff()
    {
        var s = new Session();
        var first = s.Handle(ClickKey);
        Assert.True(first.Consumed);
        Assert.Equal(new[] { Effect.Scan(Mode.Click) }, first.Effects);
        Assert.Equal(new[] { Effect.Hide }, s.Handle(ClickKey).Effects);
        Assert.Equal(Mode.Idle, s.Mode);
    }

    [Fact] public void OrdinaryKeysSkipTheActivationCheck()
    {
        int checks = 0;
        new Session().Handle(Type("a"), () => { checks++; return true; });
        Assert.Equal(0, checks);
    }

    [Fact] public void BlockedActivationPassesShortcutThrough()
    {
        var s = new Session();
        Assert.False(s.Handle(ClickKey, () => false).Consumed);
        Assert.Equal(Mode.Idle, s.Mode);
    }

    [Fact] public void SwitchingModeResetsState()
    {
        var s = Clicking();
        s.Settings.ScrollModeEnabled = true;
        s.Handle(Type("s"));
        Assert.Equal(new[] { Effect.Hide, Effect.Scan(Mode.Scroll) }, s.Handle(ScrollKey).Effects);
        Assert.Empty(s.Query);
        Assert.Empty(s.Items);
    }

    [Fact] public void LateScanResultIsDroppedAfterEscape()
    {
        var s = new Session();
        s.Handle(ClickKey);
        s.Handle(Esc);
        Assert.Empty(s.Load(new[] { new Item("x", "Button", "a") }));
    }

    [Fact] public void SearchRanksExactThenPrefixThenSubstring()
    {
        var s = Clicking();
        TypeName(s, "save");
        Assert.Equal(new[] { 1, 0, 2 }, s.Visible);
        Assert.Equal(new[] { Effect.Clicking(1, ClickKind.Left), Effect.Hide }, s.Handle(Enter).Effects);
    }

    [Fact] public void RepeatedLettersAreKept()
    {
        var s = Clicking(new[] { "Access" });
        TypeName(s, "cc");
        Assert.Equal("cc", s.Query);
    }

    [Fact] public void BackspaceWidensSearch()
    {
        var s = Clicking();
        TypeName(s, "qu");
        Assert.Equal(new[] { 3 }, s.Visible);
        s.Handle(Press(Vk.Back));
        s.Handle(Press(Vk.Back));
        Assert.Equal(4, s.Visible.Count);
    }

    [Fact] public void EnterWithNoMatchDoesNothing()
    {
        var s = Clicking();
        s.Handle(Type("z"));
        var r = s.Handle(Enter);
        Assert.True(r.Consumed);
        Assert.Empty(r.Effects);
        Assert.Equal(Mode.Click, s.Mode);
    }

    [Fact] public void AltLettersClickByLabel()
    {
        var s = Clicking();
        int expected = s.Items.FindIndex(i => i.Label == "d");
        Assert.Equal(new[] { Effect.Clicking(expected, ClickKind.Left), Effect.Hide }, s.Handle(Type("d", Mods.Alt)).Effects);
    }

    [Fact] public void TwoLetterLabelNeedsBothLetters()
    {
        var s = Clicking(Enumerable.Range(0, 40).Select(i => "item " + i).ToArray());
        var label = s.Items[30].Label;
        Assert.Equal(new[] { Effect.Render }, s.Handle(Type(label.Substring(0, 1), Mods.Alt)).Effects);
        Assert.Equal(Effect.Clicking(30, ClickKind.Left), s.Handle(Type(label.Substring(1), Mods.Alt)).Effects[0]);
    }

    [Fact] public void ClickModifiers()
    {
        var right = Clicking(); TypeName(right);
        Assert.Equal(Effect.Clicking(0, ClickKind.Right), right.Handle(Press(Vk.Return, Mods.Shift)).Effects[0]);
        var ctrl = Clicking(); TypeName(ctrl);
        Assert.Equal(Effect.Clicking(0, ClickKind.Command), ctrl.Handle(Press(Vk.Return, Mods.Ctrl)).Effects[0]);
        var file = Clicking(role: Item.Openable); TypeName(file);
        Assert.Equal(Effect.Clicking(0, ClickKind.Double), file.Handle(Enter).Effects[0]);
    }

    [Theory]
    [InlineData(Vk.Tab, Mods.Shift)]
    [InlineData(Vk.Y, Mods.Ctrl)]
    public void BackwardCycleKeys(int code, Mods mods)
    {
        var s = Clicking();
        Assert.True(s.Handle(Press(code, mods)).Consumed);
        Assert.Equal(3, s.FocusedIndex);
    }

    [Theory]
    [InlineData(Vk.Tab, Mods.Alt)]
    [InlineData(Vk.Q, Mods.Ctrl)]
    [InlineData(Vk.C, Mods.Ctrl)]
    [InlineData(Vk.F4, Mods.Alt)]
    [InlineData(Vk.Space, Mods.Alt)]
    [InlineData(Vk.Escape, Mods.Alt)]
    [InlineData(Vk.D0, Mods.Win)]
    public void SystemShortcutsExitAndPassThrough(int code, Mods mods)
    {
        var s = Clicking();
        var r = s.Handle(Press(code, mods));
        Assert.False(r.Consumed);
        Assert.Equal(new[] { Effect.Hide }, r.Effects);
        Assert.Equal(Mode.Idle, s.Mode);
    }

    [Fact] public void LabelsOnlyModeIgnoresNamesAndClicksAtOnce()
    {
        var s = new Session(new Settings { LabelsOnlyMode = true });
        s.Handle(ClickKey);
        s.Load(new[] { new Item("Save", "Button", "a"), new Item("Open", "Button", "b") });
        Assert.Equal(new[] { Effect.Render }, s.Handle(Type("s")).Effects);
        Assert.Empty(s.Visible);
        s.Handle(Press(Vk.Back));
        Assert.Equal(new[] { Effect.Clicking(1, ClickKind.Left), Effect.Hide }, s.Handle(Type("b")).Effects);
    }

    [Fact] public void LabelTypedDuringScanClicksWhenResultsArrive()
    {
        var s = new Session(new Settings { LabelsOnlyMode = true });
        s.Handle(ClickKey);
        s.Handle(Type("b"));
        var effects = s.Load(new[] { new Item("Save", "Button", "a"), new Item("Open", "Button", "b") });
        Assert.Equal(Effect.Clicking(1, ClickKind.Left), effects[0]);
    }

    [Fact] public void ContinuousModeStaysActiveAndRescans()
    {
        var s = Clicking(new[] { "Save", "Open" }, settings: new Settings { ContinuousMode = true });
        TypeName(s, "open");
        Assert.Equal(new[] { Effect.Clicking(1, ClickKind.Left), Effect.Hide, Effect.Rescan(Mode.Click) }, s.Handle(Enter).Effects);
        Assert.Equal(Mode.Click, s.Mode);
        Assert.Empty(s.Query);
        Assert.Equal(new[] { Effect.Hide }, s.Handle(Esc).Effects);
    }

    [Theory]
    [InlineData("h", 120, 0)]
    [InlineData("j", 0, -120)]
    [InlineData("k", 0, 120)]
    [InlineData("l", -120, 0)]
    public void ScrollDirections(string key, int dx, int dy) =>
        Assert.Equal(new[] { Effect.Scroll(dx, dy) }, Scrolling().Handle(Type(key)).Effects);

    [Fact] public void ScrollAreaSelectionByDigit()
    {
        var s = Scrolling();
        Assert.Equal(new[] { Effect.Focus(2), Effect.Render }, s.Handle(new KeyPress("2", Vk.D0 + 2)).Effects);
        Assert.Empty(s.Handle(new KeyPress("7", Vk.D0 + 7)).Effects);
        Assert.Equal(2, s.FocusedIndex);
    }

    [Fact] public void ScrollArrowsAndShiftSpeedAndKeyPresets()
    {
        var s = Scrolling();
        Assert.Equal(new[] { Effect.Scroll(0, -120) }, s.Handle(Press(Vk.Down)).Effects);
        Assert.Equal(new[] { Effect.Scroll(0, -1200) }, s.Handle(Press(Vk.Down, Mods.Shift)).Effects);
        Assert.Empty(s.Handle(Type("i")).Effects);
        var ijkl = Scrolling(1, new Settings { ScrollKeys = KeySet.Ijkl });
        Assert.Equal(new[] { Effect.Scroll(0, 120) }, ijkl.Handle(Type("i")).Effects);
        Assert.Equal(new[] { Effect.Scroll(-120, 0) }, ijkl.Handle(Type("l")).Effects);
    }

    static Session Auto(params string[] titles) => Clicking(titles, settings: new Settings { ReturnToClick = false });

    [Fact] public void WithoutEnterAUniqueNameClicksAfterThePause()
    {
        var s = Auto("Downloads", "Documents", "Desktop");
        var versions = "des".SelectMany(c => s.Handle(Type(c.ToString())).Effects).Where(e => e.Kind == EffectKind.AutoClick).Select(e => e.Index).ToList();
        Assert.Equal(3, versions.Count);
        Assert.Empty(s.AutoClick(versions[0]));
        Assert.Equal(new[] { 2 }, s.Visible);
        Assert.Equal(Effect.Clicking(2, ClickKind.Left), s.AutoClick(versions[2])[0]);
    }

    [Fact] public void WithoutEnterSeveralMatchesWait()
    {
        var s = Auto("Downloads", "Documents", "Desktop");
        s.Handle(Type("d"));
        var last = s.Handle(Type("o")).Effects.Last();
        Assert.Equal(EffectKind.AutoClick, last.Kind);
        Assert.Empty(s.AutoClick(last.Index));
    }

    [Fact] public void EnterToClickNeverSchedulesAnAutoClick() =>
        Assert.DoesNotContain(Clicking().Handle(Type("s")).Effects, e => e.Kind == EffectKind.AutoClick);

    [Fact] public void EnterWithNothingTypedDoesNotClickTheFirstLabel()
    {
        var s = Clicking(new[] { "Apple", "File" });
        Assert.Empty(s.Handle(Enter).Effects);
        s.Handle(Press(Vk.Tab));
        Assert.Equal(Effect.Clicking(1, ClickKind.Left), s.Handle(Enter).Effects[0]);
    }

    [Fact] public void ContinuousModeLeavesAfterClickingATextField()
    {
        var s = new Session(new Settings { ContinuousMode = true });
        s.Activate(Mode.Click);
        s.Load(new[] { new Item("Address and search bar", "Edit", "a"), new Item("Reload", "Button", "s") });
        TypeName(s, "address");
        Assert.Equal(new[] { Effect.Clicking(0, ClickKind.Left), Effect.Hide }, s.Handle(Enter).Effects);
        Assert.Equal(Mode.Idle, s.Mode);
    }

    [Theory]
    [InlineData(Vk.Tab, Mods.Alt)]
    [InlineData(Vk.Tab, Mods.Ctrl)]
    [InlineData(Vk.Right, Mods.Ctrl | Mods.Win)]
    public void ContinuousModeSurvivesSwitching(int code, Mods mods)
    {
        var s = Clicking(settings: new Settings { ContinuousMode = true });
        var r = s.Handle(Press(code, mods));
        Assert.False(r.Consumed);
        Assert.Equal(new[] { Effect.Hide, Effect.Rescan(Mode.Click) }, r.Effects);
        Assert.Equal(Mode.Click, s.Mode);
    }

    [Fact] public void FollowEndsTheModeWithoutContinuousMode()
    {
        var s = Clicking();
        Assert.Equal(new[] { Effect.Hide }, s.Follow());
        Assert.Equal(Mode.Idle, s.Mode);
    }

    [Fact] public void LabelsAreOnlyRefreshedBeforeTyping()
    {
        var s = Clicking(new[] { "Save", "Open" });
        Assert.True(s.CanRefresh);
        s.Handle(Type("o"));
        Assert.False(s.CanRefresh);
    }

    [Fact] public void ScrollModeIsOffUntilTurnedOn()
    {
        var s = new Session();
        Assert.False(s.Handle(ScrollKey).Consumed);
        s.Settings.ScrollModeEnabled = true;
        s.Handle(ScrollKey);
        Assert.Equal(Mode.Scroll, s.Mode);
    }

    [Fact] public void ReturnPressedBeforeScanFinishesStillClicks()
    {
        var s = new Session();
        s.Activate(Mode.Click);
        TypeName(s, "ab");
        s.Handle(Enter);
        var effects = s.Load(new[] { new Item("zzz", "Button", "a"), new Item("abc", "Button", "b") });
        Assert.Equal(Effect.Clicking(1, ClickKind.Left), effects[0]);
    }

    [Fact] public void TypingABadgeLabelSelectsThatElement()
    {
        var s = new Session();
        s.Activate(Mode.Click);
        s.Load(new[] { new Item("Du Not Match Me", "Button", "aa"), new Item("New Tab", "TabItem", "du") });
        TypeName(s, "du");
        Assert.Equal(1, s.FocusedIndex);
    }

    [Fact] public void HeldShortcutKeyDoesNotFillTheSearch()
    {
        var s = Clicking();
        Assert.True(s.Handle(new KeyPress("k", Vk.K, Mods.None, isRepeat: true)).Consumed);
        Assert.Empty(s.Query);
    }

    [Fact] public void LabelsCanBeTypedOnANonLatinLayout()
    {
        var s = Clicking(new[] { "Back", "Save" }, settings: new Settings { LabelsOnlyMode = true });
        Assert.Equal(Effect.Clicking(1, ClickKind.Left), s.Handle(new KeyPress("ы", Vk.S, latin: "s")).Effects[0]);
    }

    [Fact] public void AnEmptyScanEndsTheMode()
    {
        var s = new Session();
        s.Activate(Mode.Click);
        Assert.Equal(new[] { Effect.Hide }, s.Load(new Item[0]));
        Assert.False(s.Handle(Type("a")).Consumed);
    }

    [Fact] public void DeletingTheSearchCancelsAQueuedEnter()
    {
        var s = new Session();
        s.Activate(Mode.Click);
        s.Handle(Type("s"));
        s.Handle(Enter);
        s.Handle(Press(Vk.Back));
        Assert.DoesNotContain(s.Load(new[] { new Item("Save", "Button", "s") }), e => e.Kind == EffectKind.Click);
    }

    [Fact] public void SeveralKeyShortcutFiresOnlyWhenAllKeysAreHeldInAnyOrder()
    {
        var mods = Mods.Ctrl | Mods.Shift | Mods.Alt;
        var settings = new Settings { ClickPrimary = new KeyCombo(Vk.K, mods, Vk.J, Vk.L) };
        foreach (var order in new[] { new[] { Vk.K, Vk.J, Vk.L }, new[] { Vk.L, Vk.J, Vk.K }, new[] { Vk.J, Vk.K, Vk.L } })
        {
            var s = new Session(settings);
            for (int i = 0; i < 2; i++)
            {
                Assert.True(s.Handle(new KeyPress("x", order[i], mods, held: order.Take(i))).Consumed);
                Assert.Equal(Mode.Idle, s.Mode);
            }
            s.Handle(new KeyPress("x", order[2], mods, held: order.Take(2)));
            Assert.Equal(Mode.Click, s.Mode);
        }
    }

    [Fact] public void SeveralKeyShortcutDoesNotTakeKeysFromIgnoredApps()
    {
        var s = new Session(new Settings { ClickPrimary = new KeyCombo(Vk.K, Mods.Ctrl, Vk.J) });
        Assert.False(s.Handle(new KeyPress("k", Vk.K, Mods.Ctrl), () => false).Consumed);
    }
}

public class RuleTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(26)] [InlineData(27)] [InlineData(160)] [InlineData(676)] [InlineData(677)]
    public void LetterLabelsAreUniqueAndPrefixFree(int count)
    {
        var labels = Labels.Letters(count);
        Assert.Equal(count, labels.Length);
        Assert.Equal(count, labels.Distinct().Count());
        Assert.True(labels.Select(l => l.Length).Distinct().Count() <= 1);
    }

    [Theory]
    [InlineData(-1, 0)] [InlineData(3, 3)] [InlineData(25, 10)]
    public void DigitLabelsAreCappedAtTen(int count, int expected) => Assert.Equal(expected, Labels.Digits(count).Length);

    [Theory]
    [InlineData("Downloads", "dwnl", true)] [InlineData("System Settings", "sysset", true)] [InlineData("System Settings", "ss", true)]
    [InlineData("Downloads", "zq", false)] [InlineData("Show Tab Bar in Safari windows", "stic", false)]
    [InlineData("Documents", "dcm", true)] [InlineData("Downloads", "d", true)] [InlineData("Documents", "x", false)]
    public void FuzzyMatching(string title, string needle, bool matches) => Assert.Equal(matches, Fuzzy.Rank(title, needle) != null);

    [Fact] public void FuzzyPrefersCloserMatches()
    {
        Assert.True(Fuzzy.Rank("Save", "save") < Fuzzy.Rank("Quick Save", "save"));
        Assert.True(Fuzzy.Rank("Quick Save", "save") < Fuzzy.Rank("Sail every", "save"));
    }

    [Fact] public void Versioning()
    {
        Assert.True(Versions.IsNewer("win-v0.10.0", "0.9.3"));
        Assert.True(Versions.IsNewer("0.3.4", "0.3.3"));
        Assert.False(Versions.IsNewer("win-v0.3.3", "0.3.3"));
        Assert.False(Versions.IsNewer("0.3", "0.3.1"));
    }

    [Fact] public void AltAloneIsATapButNotInACombination()
    {
        var tap = new ModifierTap();
        Assert.False(tap.Change(Mods.Alt, 0));
        Assert.False(tap.Change(Mods.Alt, 0.1)); // key repeat
        Assert.True(tap.Change(Mods.None, 0.2));
        tap.Change(Mods.Alt, 1);
        Assert.False(tap.Change(Mods.None, 2));
        tap.Change(Mods.Alt, 3); tap.Interrupt();
        Assert.False(tap.Change(Mods.None, 3.1));
        tap.Change(Mods.Alt, 4); tap.Change(Mods.Alt | Mods.Shift, 4.1); tap.Change(Mods.Alt, 4.2);
        Assert.False(tap.Change(Mods.None, 4.3));
        tap.Change(Mods.Ctrl, 5); tap.Change(Mods.Ctrl | Mods.Alt, 5.1); tap.Change(Mods.Alt, 5.2);
        Assert.False(tap.Change(Mods.None, 5.3));
    }

    static Spot S(string role, string title, double x, double y, double w, double h) => new Spot(title, role, new Rect(x, y, w, h));

    [Fact] public void RowWithNameFieldKeepsOnlyTheOpenableThing()
    {
        var list = new[] { S("Row", "a.txt", 484, 258, 716, 36), S("Openable", "a.txt", 548, 267, 117, 18), S("Row", "side", 304, 644, 163, 40), S("Button", "Eject", 433, 650, 14, 11) };
        Assert.Equal(new[] { "a.txt:Openable", "side:Row", "Eject:Button" }, Geometry.WithoutCoveringRows(list, x => x, "Openable").Select(x => x.Title + ":" + x.Role));
    }

    [Fact] public void ButtonEchoingItsRowNameIsDropped()
    {
        var list = new[] { S("Row", "Siri", 872, 486, 246, 40), S("Button", "Siri", 886, 490, 56, 32), S("Button", "Details for Siri", 1000, 490, 13, 13) };
        Assert.Equal(new[] { "Siri", "Details for Siri" }, Geometry.WithoutEchoes(list, x => x).Select(x => x.Title));
    }

    [Fact] public void GroupEchoingALinkIsDropped()
    {
        var list = new[] { S("Hyperlink", "Home", 0, 0, 20, 20), S("Group", "Home", 0, 1, 20, 20), S("Group", "Home", 70, 0, 20, 20) };
        Assert.Equal(2, Geometry.WithoutGroupEchoes(list, x => x).Count);
    }

    [Fact] public void DuplicatesAndReadingOrder()
    {
        var list = new[] { S("Button", "a", 0, 0, 5.8, 10), S("Button", "b", 0.2, 0, 5.8, 10), S("Hyperlink", "c", 0.2, 0, 5.8, 10) };
        Assert.Equal(new[] { "a", "c" }, Geometry.Unique(list, x => x).Select(x => x.Title));
        var order = new[] { S("B", "low", 45, 95, 10, 10), S("B", "right", 85, 0, 10, 4), S("B", "left", 5, 0, 10, 6) };
        Assert.Equal(new[] { "left", "right", "low" }, Geometry.ReadingOrder(order, x => x).Select(x => x.Title));
    }

    [Fact] public void BadgesStayOffTheContentAndOnScreen()
    {
        var row = Geometry.BadgeAnchor(new Rect(100, 0, 90, 18), 22, 16);
        Assert.Equal(105, row.X + 11);
        var button = Geometry.BadgeAnchor(new Rect(0, 0, 48, 48), 22, 16);
        Assert.Equal(40, button.Y);
        Assert.Equal(20, Geometry.BadgeAnchor(new Rect(0, 0, 24, 20), 22, 16).Y);
        var edge = Geometry.BadgeRect(new Point(100, 0), 20, 14, 100, 100);
        Assert.Equal(80, edge.X);
        Assert.Equal(0, edge.Y);
        var stepped = Geometry.StepAside(edge, new[] { edge }, 100, 100);
        Assert.False(stepped.Intersects(edge));
    }

    [Fact] public void APushedBadgeNeverLandsOnAMenuName()
    {
        // A packed toolbar right under a menu bar: rows above are menu names, so overflow goes below.
        var menus = new[] { new Rect(0, 78, 600, 20) };
        var placed = new System.Collections.Generic.List<Rect>();
        for (int i = 0; i < 16; i++)
        {
            var wanted = Geometry.BadgeRect(new Point(100 + i * 16, 110), 22, 17, 1024, 768);
            var rect = Geometry.StepAside(wanted, placed, 1024, 768, menus);
            if (!rect.Equals(wanted)) Assert.False(rect.Intersects(menus[0]), "moved onto the menu: " + rect);
            placed.Add(rect);
        }
    }

    [Fact] public void PackedBadgesNeverCoverEachOther()
    {
        // A crowded notification area against the right edge of the screen.
        var placed = new System.Collections.Generic.List<Rect>();
        for (int i = 0; i < 12; i++)
        {
            var wanted = Geometry.BadgeRect(new Point(760 + i * 24, 500), 30, 20, 1024, 768);
            var rect = Geometry.StepAside(wanted, placed, 1024, 768);
            Assert.DoesNotContain(placed, rect.Intersects);
            Assert.True(rect.X >= 0 && rect.MaxX <= 1024 && rect.Y <= wanted.Y + rect.Height + 1);
            placed.Add(rect);
        }
    }

    [Fact] public void ScrollAreasBiggestFirstWithoutEchoes()
    {
        var areas = new[] { new Rect(0, 0, 100, 100), new Rect(0, 0, 500, 500), new Rect(2, 2, 496, 496) };
        var kept = Geometry.ScrollAreas(areas, r => r);
        Assert.Equal(2, kept.Count);
        Assert.Equal(500, kept[0].Width);
    }
}

public class SettingsTests
{
    static string TempFile() { var d = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()); Directory.CreateDirectory(d); return Path.Combine(d, "settings.json"); }

    [Fact] public void EverySettingSurvivesARestart()
    {
        var s = new Settings
        {
            OptionTapClick = true, TypingScrollEnabled = true, ArrowLayerEnabled = true, CapsLockAsOption = true, ContinuousMode = true,
            LabelsOnlyMode = true, ReturnToClick = false, RunAsAdmin = true, WelcomeShown = true, ScrollModeEnabled = true,
            ScrollSpeed = 90, MaxTargets = 30, LabelSize = LabelSize.Large, Appearance = AppearanceMode.Dark, ArrowHold = ArrowHold.Win,
            ArrowKeys = KeySet.Wasd, ScrollKeys = KeySet.Ijkl, TypingScrollHold = ScrollHold.AltShift, TypingScrollKeys = KeySet.Vim,
            ClickPrimary = new KeyCombo(Vk.K, Mods.Ctrl | Mods.Win, Vk.L), TypingScrollUp = new KeyCombo(Vk.Up, Mods.Alt | Mods.Ctrl),
        };
        s.IgnoredApps.Add("notepad");
        var back = Settings.FromJson(s.ToJson());
        Assert.Equal(s.ToJson(), back.ToJson());
        Assert.NotEqual(s.ToJson(), new Settings().ToJson());
        Assert.Equal(s.ClickPrimary, back.ClickPrimary);
        Assert.Contains("notepad", back.IgnoredApps);
    }

    [Fact] public void MissingAndWrongTypedFieldsFallBack()
    {
        var s = Settings.FromJson("{\"labelsOnlyMode\": true, \"scrollSpeed\": \"fast\"}");
        Assert.True(s.LabelsOnlyMode);
        Assert.Equal(120, s.ScrollSpeed);
        Assert.Equal(new Settings().ClickPrimary, s.ClickPrimary);
    }

    [Theory]
    [InlineData(-5, 1, 1)] [InlineData(99999, 676, 1200)]
    public void NumbersAreClamped(int input, int targets, int speed)
    {
        var s = Settings.FromJson("{\"maxTargets\": " + input + ", \"scrollSpeed\": " + input + "}");
        Assert.Equal(targets, s.MaxTargets);
        Assert.Equal(speed, s.ScrollSpeed);
    }

    [Fact] public void CapsLockHasOneJobAndABadEscapeIsAFormatError()
    {
        var both = Settings.FromJson("{\"capsLockAsOption\":true,\"capsLockTogglesArrows\":true}");
        Assert.True(both.CapsLockAsOption);
        Assert.False(both.CapsLockTogglesArrows);
        Assert.Throws<System.FormatException>(() => Settings.FromJson("{\"a\":\"\\u-001\"}"));
    }

    [Fact] public void LettersAloneOrWithShiftAreRejectedButFunctionKeysAreAllowed()
    {
        var bare = Settings.FromJson("{\"clickActivationPrimary\": {\"keyCode\": 65, \"modifiers\": []}}");
        Assert.Equal(new Settings().ClickPrimary, bare.ClickPrimary);
        var shift = Settings.FromJson("{\"clickActivationPrimary\": {\"keyCode\": 65, \"modifiers\": [\"shift\"]}}");
        Assert.Equal(new Settings().ClickPrimary, shift.ClickPrimary);
        Assert.True(new KeyCombo(Vk.F1, Mods.None).IsSafeGlobalShortcut);
        Assert.True(new KeyCombo(Vk.F1, Mods.Shift).IsSafeGlobalShortcut);
        Assert.False(new KeyCombo(Vk.Space, Mods.Shift).IsSafeGlobalShortcut);
        Assert.True(new KeyCombo(Vk.A, Mods.Alt | Mods.Shift).IsSafeGlobalShortcut);
    }

    [Fact] public void ClashingAndSystemShortcutsAreRefused()
    {
        var plain = new KeyCombo(Vk.K, Mods.Ctrl | Mods.Shift);
        Assert.True(plain.Conflicts(new KeyCombo(Vk.J, Mods.Ctrl | Mods.Shift, Vk.K)));
        Assert.False(plain.Conflicts(new KeyCombo(Vk.K, Mods.Ctrl)));
        Assert.False(new KeyCombo(Vk.Q, Mods.Ctrl).IsSafeGlobalShortcut);
        Assert.False(new KeyCombo(Vk.Tab, Mods.Alt).IsSafeGlobalShortcut);
        Assert.False(new KeyCombo(Vk.K, Mods.None, Vk.J).IsSafeGlobalShortcut);
        Assert.False(new KeyCombo(Vk.K, Mods.Ctrl, Vk.J, Vk.L, Vk.A).IsSafeGlobalShortcut);
        Assert.Equal("Ctrl+Shift+K+J", new KeyCombo(Vk.K, Mods.Ctrl | Mods.Shift, Vk.J).Display);
        Assert.Equal("Alt+;", new Settings().TypingScrollUp.Display);
    }

    [Fact] public void MissingFileWritesDefaultsAndBrokenFileIsBackedUp()
    {
        var path = TempFile();
        Assert.Equal(new Settings().ToJson(), SettingsFile.Load(path).ToJson());
        Assert.True(File.Exists(path));
        File.WriteAllText(path, "{ broken");
        Assert.Equal(new Settings().ToJson(), SettingsFile.Load(path).ToJson());
        Assert.Equal("{ broken", File.ReadAllText(path + ".invalid"));
    }

    [Fact] public void AFileThatCannotBeReadIsNeverWrittenOver()
    {
        var path = TempFile();
        File.WriteAllText(path, "mine");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.True(SettingsFile.Load(path).WelcomeShown);
        Assert.False(SettingsFile.Save(new Settings(), path));
        Assert.Equal("mine", File.ReadAllText(path));
    }

    [Fact] public void ScrollWhileTyping()
    {
        var s = new Settings { TypingScrollHold = ScrollHold.CtrlAlt };
        KeyPress P(string k, Mods m, int code = 0) => new KeyPress(k, code != 0 ? code : char.ToUpperInvariant(k[0]), m);
        Assert.Null(s.TypingScroll(P("k", Mods.Ctrl | Mods.Alt)));
        s.TypingScrollEnabled = true;
        Assert.Equal(new[] { 0, -120 }, s.TypingScroll(P("k", Mods.Ctrl | Mods.Alt)));
        Assert.Equal(new[] { 0, 1200 }, s.TypingScroll(P("i", Mods.Ctrl | Mods.Alt | Mods.Shift)));
        Assert.Null(s.TypingScroll(P("i", Mods.Alt)));
        Assert.True(s.TypingScrollTakes(s.ClickSecondary));
        Assert.False(s.TypingScrollTakes(s.ClickPrimary));
        s.TypingScrollHold = ScrollHold.Custom;
        Assert.Equal(new[] { 0, 120 }, s.TypingScroll(P(";", Mods.Alt, Vk.Semicolon)));
        Assert.Equal(new[] { 0, -120 }, s.TypingScroll(P("'", Mods.Alt, Vk.Quote)));
        Assert.Null(s.TypingScroll(P("j", Mods.Alt)));
    }

    [Fact] public void ArrowLayer()
    {
        var s = new Settings();
        KeyPress P(string k, Mods m) => new KeyPress(k, char.ToUpperInvariant(k[0]), m);
        Assert.Null(s.ArrowLayerOutput(P("j", Mods.Alt)));
        s.ArrowLayerEnabled = true;
        Assert.Equal(new KeyCombo(Vk.Left, Mods.None), s.ArrowLayerOutput(P("j", Mods.Alt)));
        Assert.Equal(new KeyCombo(Vk.Up, Mods.Shift), s.ArrowLayerOutput(P("i", Mods.Alt | Mods.Shift)));
        Assert.Equal(new KeyCombo(Vk.Home, Mods.Shift), s.ArrowLayerOutput(P("j", Mods.Alt | Mods.Ctrl | Mods.Shift)));
        Assert.Equal(new KeyCombo(Vk.End, Mods.Ctrl), s.ArrowLayerOutput(P("k", Mods.Alt | Mods.Ctrl)));
        Assert.Null(s.ArrowLayerOutput(P("j", Mods.None)));
        s.ArrowHold = ArrowHold.Ctrl;
        Assert.Equal(new KeyCombo(Vk.Right, Mods.None), s.ArrowLayerOutput(P("l", Mods.Ctrl)));
        Assert.Null(s.ArrowLayerOutput(P("l", Mods.Alt)));
    }

    [Fact] public void ArrowKeysTakenByScrollAreReported()
    {
        var s = new Settings { ArrowLayerEnabled = true, TypingScrollEnabled = true, TypingScrollKeys = KeySet.Vim, TypingScrollHold = ScrollHold.AltShift };
        Assert.Equal(new[] { "j", "k", "l" }, s.ArrowKeysTakenByScroll);
        s.TypingScrollHold = ScrollHold.CtrlWin;
        Assert.Empty(s.ArrowKeysTakenByScroll);
        s.TypingScrollHold = ScrollHold.Custom;
        s.TypingScrollUp = new KeyCombo(Vk.K, Mods.Alt | Mods.Shift);
        s.TypingScrollDown = new KeyCombo(Vk.J, Mods.Alt | Mods.Shift);
        Assert.Equal(new[] { "j", "k" }, s.ArrowKeysTakenByScroll);
    }
}

public class RouterTests
{
    double _time = 10;
    Router New(Settings settings = null) => new Router(new Session(settings));
    Outcome Down(Router r, int vk, int scan = 0) => r.Key(vk, scan, true, _time += 0.01);
    Outcome Up(Router r, int vk, int scan = 0) => r.Key(vk, scan, false, _time += 0.01);

    [Fact] public void TheHiddenSecondShortcutGivesWayToArrowKeys()
    {
        var r = New(new Settings { ArrowLayerEnabled = true });
        Down(r, Vk.LControl); Down(r, Vk.LAlt);
        var outcome = Down(r, Vk.K);
        Assert.Equal(new KeyCombo(Vk.End, Mods.Ctrl), outcome.Send);
        Assert.Equal(Mode.Idle, r.Session.Mode);
        // Held, it repeats as the arrow.
        Assert.Equal(new KeyCombo(Vk.End, Mods.Ctrl), Down(r, Vk.K).Send);
        Up(r, Vk.K);
        // The press that closes Click mode, held, types nothing.
        Up(r, Vk.LControl); Up(r, Vk.LAlt);
        r.Session.Activate(Mode.Click, true);
        Down(r, Vk.LControl); Down(r, Vk.LAlt); Down(r, Vk.K);
        Assert.Equal(Mode.Idle, r.Session.Mode);
        Assert.Null(Down(r, Vk.K).Send);
        r = New();
        Down(r, Vk.LControl); Down(r, Vk.LAlt); Down(r, Vk.K);
        Assert.Equal(Mode.Click, r.Session.Mode);
    }

    [Fact] public void AShortcutThatNowScrollsCannotBeRecorded()
    {
        var r = New(new Settings { TypingScrollEnabled = true, TypingScrollHold = ScrollHold.CtrlAlt, TypingScrollKeys = KeySet.Ijkl });
        r.StartRecording(ShortcutSlot.Click);
        Down(r, Vk.LControl); Down(r, Vk.LAlt); Down(r, Vk.K);
        var outcome = Up(r, Vk.K);
        Assert.Null(outcome.NewSettings);
        Assert.Contains("scrolls", r.RecordingHint);
    }

    [Theory, InlineData("&", '1'), InlineData("é", '2'), InlineData("à", '0')]
    public void ShiftOnTheNumberRowTypesTheDigit(string unshifted, char key)
    {
        var r = New();
        r.CharOf = vk => vk == key ? unshifted : null;
        r.Session.Activate(Mode.Click, true);
        r.Session.Load(new[] { new Item("Windows " + key, "Button", "aa"), new Item("Other", "Button", "as") });
        Down(r, Vk.LShift); Down(r, key); Up(r, key);
        Assert.Equal(key.ToString(), r.Session.Query);
    }

    void Activate(Router r)
    {
        Down(r, Vk.LControl); Down(r, Vk.LShift); Down(r, Vk.K);
        Up(r, Vk.K); Up(r, Vk.LShift); Up(r, Vk.LControl);
    }

    void Load(Router r, params string[] titles)
    {
        var labels = Labels.Letters(titles.Length);
        r.Session.Load(titles.Select((t, i) => new Item(t, "Button", labels[i])));
    }

    [Fact] public void ShortcutIsSwallowedWithItsReleaseAndMasked()
    {
        var r = New();
        Down(r, Vk.LControl); Down(r, Vk.LShift);
        var press = Down(r, Vk.K);
        Assert.True(press.Swallow);
        Assert.True(press.Mask);
        Assert.Equal(Effect.Scan(Mode.Click), press.Effects.Single());
        Assert.True(Up(r, Vk.K).Swallow);
        Assert.False(Up(r, Vk.LShift).Swallow);
    }

    [Fact] public void PlainTypingPassesThrough()
    {
        var r = New();
        Assert.False(Down(r, Vk.A).Swallow);
        Assert.False(Up(r, Vk.A).Swallow);
    }

    [Fact] public void RepeatsOfASwallowedKeyStaySwallowed()
    {
        var r = New();
        Activate(r);
        Load(r, "Save");
        Down(r, Vk.S);
        Down(r, Vk.Return);       // clicks and ends the mode
        Assert.Equal(Mode.Idle, r.Session.Mode);
        Assert.True(Down(r, Vk.Return).Swallow);
        Assert.True(Up(r, Vk.Return).Swallow);
    }

    [Fact] public void StillHeldShortcutModifiersAreForgivenForAMoment()
    {
        var r = New();
        Down(r, Vk.LControl); Down(r, Vk.LShift); Down(r, Vk.K); Up(r, Vk.K);
        Load(r, "Save", "Quit");
        var typed = Down(r, Vk.Q);     // Ctrl+Shift still down: read as a plain q
        Assert.True(typed.Swallow);
        Assert.Equal("q", r.Session.Query);
    }

    [Fact] public void ForgivenessEndsAfter900ms()
    {
        var r = New();
        Down(r, Vk.LControl); Down(r, Vk.LShift); Down(r, Vk.K); Up(r, Vk.K);
        Load(r, "Save", "Quit");
        _time += 2;
        Assert.False(Down(r, Vk.Q).Swallow);
        Assert.Equal(Mode.Idle, r.Session.Mode);
    }

    [Fact] public void TappedAltReleaseIsReplacedSoNoMenuBarOpens()
    {
        var r = New(new Settings { OptionTapClick = true });
        Down(r, Vk.LAlt);
        var up = Up(r, Vk.LAlt);
        Assert.True(up.Swallow);
        Assert.Equal((int?)Vk.LAlt, up.ReleaseModifier);
        Down(r, Vk.LAlt);                       // second tap closes
        Assert.Equal((int?)Vk.LAlt, Up(r, Vk.LAlt).ReleaseModifier);
        Assert.Equal(Mode.Idle, r.Session.Mode);
    }

    [Fact] public void AltReleaseIsLeftAloneWhenTapDoesNothing()
    {
        var r = New();
        Down(r, Vk.LAlt);
        var up = Up(r, Vk.LAlt);
        Assert.False(up.Swallow);
        Assert.Null(up.ReleaseModifier);
    }

    [Fact] public void AltTapOpensAndCloses()
    {
        var r = New(new Settings { OptionTapClick = true });
        Down(r, Vk.LAlt);
        Assert.Equal(Effect.Scan(Mode.Click), Up(r, Vk.LAlt).Effects.Single());
        Load(r, "Save");
        Down(r, Vk.LAlt);
        Assert.Contains(Effect.Hide, Up(r, Vk.LAlt).Effects);
        Assert.Equal(Mode.Idle, r.Session.Mode);
    }

    [Fact] public void AltGrIsNotATapAndNotPlainAlt()
    {
        var r = New(new Settings { OptionTapClick = true });
        Down(r, Vk.LControl, 0x21D); Down(r, Vk.RAlt);
        Assert.Equal(Mods.Ctrl | Mods.Alt, r.Modifiers);
        Up(r, Vk.LControl, 0x21D);
        Assert.Empty(Up(r, Vk.RAlt).Effects);
        Assert.Equal(Mods.None, r.Modifiers);
    }

    [Fact] public void CapsLockActsAsAlt()
    {
        var r = New(new Settings { CapsLockAsOption = true, ArrowLayerEnabled = true });
        var down = Down(r, Vk.CapsLock);
        Assert.True(down.Swallow);
        Assert.True(down.InjectAlt);
        var arrow = Down(r, Vk.J);
        Assert.Equal(new KeyCombo(Vk.Left, Mods.None), arrow.Send);
        Assert.True(arrow.Swallow);
        Assert.False(Up(r, Vk.CapsLock).InjectAlt);
        Assert.Equal(Mods.None, r.Modifiers);
    }

    [Fact] public void CapsLockIsUntouchedByDefault() => Assert.False(Down(New(), Vk.CapsLock).Swallow);

    [Fact] public void ArrowLayerAndScrollSkipIgnoredApps()
    {
        var r = New(new Settings { ArrowLayerEnabled = true, TypingScrollEnabled = true });
        r.AppIgnored = () => true;
        Down(r, Vk.LAlt);
        Assert.False(Down(r, Vk.J).Swallow);
        Assert.False(Down(r, Vk.Semicolon).Swallow);
    }

    [Fact] public void ScrollWhileTypingScrollsAndSwallows()
    {
        var r = New(new Settings { TypingScrollEnabled = true });
        Down(r, Vk.LAlt);
        var o = Down(r, Vk.Semicolon);
        Assert.True(o.Swallow);
        Assert.Equal(Effect.Scroll(0, 120), o.Effects.Single());
    }

    [Fact] public void MissedModifierReleaseIsNoticed()
    {
        var r = New();
        Down(r, Vk.LControl);
        r.StillDown = vk => false;
        Assert.False(Down(r, Vk.A).Swallow);
        Assert.Equal(Mods.None, r.Modifiers);
    }

    Outcome Record(Router r, ShortcutSlot slot, int[] modifiers, params int[] keys)
    {
        r.StartRecording(slot);
        foreach (var m in modifiers) Down(r, m);
        foreach (var k in keys) Assert.True(Down(r, k).Swallow);
        Outcome result = null;
        foreach (var k in keys.Reverse()) { var o = Up(r, k); if (o.RecordingChanged) result = o; }
        foreach (var m in modifiers) Up(r, m);
        return result;
    }

    [Fact] public void RecordingAThreeKeyShortcut()
    {
        var r = New();
        var o = Record(r, ShortcutSlot.Click, new[] { Vk.LControl, Vk.LAlt }, Vk.K, Vk.J, Vk.L);
        Assert.Equal(new KeyCombo(Vk.K, Mods.Ctrl | Mods.Alt, Vk.J, Vk.L), o.NewSettings.ClickPrimary);
        Assert.Equal(o.NewSettings.ClickPrimary, o.NewSettings.ClickSecondary);
        Assert.Null(r.Recording);
    }

    [Theory]
    [InlineData(Vk.LControl, Vk.Q, "belongs to Windows")]
    [InlineData(0, Vk.A, "Hold Ctrl")]
    public void RecordingRefusesWithAReason(int modifier, int key, string reason)
    {
        var r = New();
        var o = Record(r, ShortcutSlot.Click, modifier == 0 ? new int[0] : new[] { modifier }, key);
        Assert.Null(o.NewSettings);
        Assert.Contains(reason, r.RecordingHint);
        Assert.NotNull(r.Recording);
        Assert.True(Down(r, Vk.Escape).RecordingChanged);
        Assert.Null(r.Recording);
    }

    [Fact] public void RecordingRefusesClashes()
    {
        var r = New(new Settings { ScrollModeEnabled = true });
        Assert.Null(Record(r, ShortcutSlot.Click, new[] { Vk.LControl, Vk.LShift }, Vk.J).NewSettings);
        Assert.Contains("clashes", r.RecordingHint);
    }

    [Fact]
    public void AKeyTheAppSawGoDownIsAlsoReleasedThere()
    {
        var router = New();
        // J is held in the app, then the shortcut opens the labels and J starts repeating.
        Assert.False(router.Key('J', 0, true, 0).Swallow);
        router.Key(Vk.LControl, 0, true, 0.1);
        router.Key(Vk.LShift, 0, true, 0.1);
        router.Key(Vk.K, 0, true, 0.2);
        Assert.True(router.Key('J', 0, true, 0.3).Swallow);
        Assert.False(router.Key('J', 0, false, 0.4).Swallow);
    }

    [Fact]
    public void CapsLockCanSwitchTheArrowKeysOnAndOff()
    {
        var router = New(new Settings { CapsLockTogglesArrows = true });
        var on = router.Key(Vk.CapsLock, 0, true, 0);
        Assert.True(on.Swallow);
        Assert.True(on.NewSettings.ArrowLayerEnabled);
        Assert.Equal("Arrow keys on", on.Notice);
        router.Session.Settings = on.NewSettings;
        // Held down, it repeats: still one switch.
        Assert.Null(router.Key(Vk.CapsLock, 0, true, 0.5).NewSettings);
        Assert.True(router.Key(Vk.CapsLock, 0, false, 0.6).Swallow);
        Assert.False(router.Key(Vk.CapsLock, 0, true, 1).NewSettings.ArrowLayerEnabled);
    }

    [Fact]
    public void CapsLockIsLeftAloneUnlessAsked()
    {
        var outcome = New().Key(Vk.CapsLock, 0, true, 0);
        Assert.False(outcome.Swallow);
        Assert.Null(outcome.NewSettings);
    }
}

public class ReleaseTests
{
    const string Feed = "[{\"tag_name\":\"v9.0.0\",\"assets\":[{\"name\":\"HacKey-9.0.0.zip\",\"browser_download_url\":\"u1\"}]},"
        + "{\"tag_name\":\"win-v0.2.0\",\"assets\":[{\"name\":\"HacKey-Windows-0.2.0.zip\",\"browser_download_url\":\"z2\"},{\"name\":\"SHA256SUMS-windows.txt\",\"browser_download_url\":\"s2\"}]},"
        + "{\"tag_name\":\"win-v0.3.0\",\"draft\":true,\"assets\":[]},{\"tag_name\":\"win-v0.1.5\",\"assets\":[]}]";

    [Fact] public void OnlyNewerWindowsReleasesCount()
    {
        var r = Releases.Pick(Feed, "0.1.0");
        Assert.Equal("win-v0.2.0", r.Tag);
        Assert.Equal("z2", r.ZipUrl);
        Assert.Equal("s2", r.SumsUrl);
        Assert.Null(Releases.Pick(Feed, "0.2.0"));
    }

    [Fact] public void ChecksumMustMatchThatFile()
    {
        Assert.True(Releases.ChecksumListed("abc  HacKey-Windows-1.zip\r\n", "ABC", "HacKey-Windows-1.zip"));
        Assert.False(Releases.ChecksumListed("abc  other.zip\n", "abc", "HacKey-Windows-1.zip"));
    }
}
