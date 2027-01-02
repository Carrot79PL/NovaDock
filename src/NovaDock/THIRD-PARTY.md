# Third-party code in NovaDock

## Vortice.Windows, SharpGen

https://github.com/amerkoleci/Vortice.Windows, https://github.com/SharpGenTools/SharpGenTools

Direct3D 11, DXGI and DirectComposition for .NET, used by `GlassLens.cs`. MIT License, used as NuGet packages.

## Atoll (dynamic-island-windows)

https://github.com/Fuwni/dynamic-island-windows

The logic that follows the current media session in `Shell/Media.cs` is adapted from Atoll.

```
MIT License

Copyright (c) 2026 Fuwni

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

```

## MacTahoe icon theme

https://github.com/vinceliuice/MacTahoe-icon-theme (commit 839848b)

The pictures in `icons/mactahoe` (folders, documents, archives, drives, bin and program tiles) are unchanged files of the MacTahoe icon theme
by Vince Liuice, licensed under the GNU General Public License, version 3. The full text is in `icons/mactahoe/COPYING`, the authors in `icons/mactahoe/AUTHORS`.
NovaDock loads them as separate files at run time; the files can be replaced. `Shell/LiveIcon.cs` also redraws the outline of the theme's folder, page and zip so that they can open.
Names and logos of programs belong to their owners.

## ManagedShell 0.0.382
https://github.com/cairoshell/ManagedShell – Apache License 2.0. Receives the icons of programs for the menu bar; the way the Windows taskbar is hidden follows its ExplorerHelper.

## Inter 4
https://github.com/rsms/inter – Copyright (c) 2016 The Inter Project Authors, SIL Open Font License 1.1 (fonts/Inter-LICENSE.txt). The typeface of NovaDock. On request copies with another internal name are made on the user's own computer to stand in for Segoe UI.

## MacTahoe icon theme, more files
Status icons (icons/mactahoe/bar), coloured folders (icons/mactahoe/colors) and the app grid (start.svg) come from the same theme and commit as above, GPL-3.0. Changed: bar/search.svg has a fixed colour instead of the one of the desktop theme.

## MacOS Minimize Animation (Windhawk mod)
https://github.com/ramensoftware/windhawk-mods/blob/main/mods/macos-minimize-animation.wh.cpp – Abdullah Masood and contributors, MIT License. The idea of the genie for every window comes from there; `Genie.cs` is our own code, works from outside the programs and contains none of the mod's.


## animate.css 3.7.2
https://github.com/animate-css/animate.css/tree/3.7.2 – Copyright (c) 2019 Daniel Eden, MIT License. The movements with which the icons appear and go away (`Shell/IconShow.cs`) are its keyframes, some shortened. Permission is granted, free of charge, to any person obtaining a copy of this software to deal in it without restriction, provided that the copyright notice and this permission notice are included in all copies. The software is provided "as is", without warranty of any kind.

## TopNotify
https://github.com/SamsidParty/TopNotify – SamsidParty and contributors, GPL-3.0. `Shell/WinToasts.cs` finds the notification window of Windows by the names listed there and makes it invisible in the same way.

## Simple Icons

The shape of the sign on the top bar and on the start screen: https://github.com/simple-icons/simple-icons (CC0 1.0). Apple and its logo are trademarks of Apple Inc.; NovaDock is not connected with Apple.

## Vanara

The layout of the COM interfaces of the file operations was checked against https://github.com/dahall/Vanara (MIT); no code was taken.
