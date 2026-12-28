# Changelog

All notable changes. Versions follow `VERSION`; each has a matching GitHub release.

## Unreleased
- If "Open at login" cannot be switched on, HacKey now says why instead of the switch just flipping back.

## 0.4.0
- **Use Option key for HacKey** (optional): press Option by itself to show the letters, press it again to hide them.
- **Scroll while typing** (optional): ⌥; scrolls up and ⌥' scrolls down; both keys can be changed.
- Continuous mode now follows you when you switch apps, and refreshes the letters when a page finishes loading late.
- Letters no longer cover buttons and names, or appear on things hidden behind another window; a right-click menu gets letters on its items only.
- Scroll mode is removed from the panel; use Scroll while typing instead.
- **Check for Updates** (panel, or right-click the menu-bar icon): downloads, verifies, installs and relaunches.
- Shortcuts can use up to 3 ordinary keys together with any modifiers (for example ⌃⌥⇧⌘K, or ⌘⇧K+J). Clashing and system shortcuts (⌘Q, ⌘Tab, ⌘C…) are refused with a reason.
- Labels appear over full-screen apps, and follow Space and display changes.
- The panel is opaque with darker captions, so a light wallpaper no longer washes it out.
- Right-click menu items below or beside the window are labelled.
- Fixes: double clicks on slow apps, scroll and scan robustness, key repeat, Cyrillic/Greek and AZERTY keyboards, custom Caps Lock mappings left alone, permission revoked while running, web pages with menu-item roles.

## 0.3.3
- Continuous mode: clicking a text field (search bar, address bar, text box) now leaves click mode so you can type straight away.

## 0.3.2
- Glass-style settings panel (cards with icons), soft keycap label badges, a green ring around the highlighted element, typed text in a pill at the bottom.
- Appearance switch: System, Light or Dark.
- Label size setting (Small, Medium, Large).
- Optional Caps Lock as Option (`hidutil`, no extra permission).
- The panel closes when you click outside it.

## 0.3.1
- Overlay shows only what you typed (no mode or count box).
- Right-click (⇧Return) works in Notion, VS Code and other web-based apps; labels move to the context menu once it opens.

## 0.3.0
- First packaged release: fuzzy name search, letter labels, continuous mode, "Press Return to click", scroll mode with selectable keys, optional arrow-key layer, settings panel, release pipeline.
