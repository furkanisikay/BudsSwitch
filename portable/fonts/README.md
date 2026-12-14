# Fonts of the Linux and macOS program

The Windows program draws with Windows' own fonts (Segoe UI Variable, Segoe Fluent Icons), which cannot be
shipped with a program for another system. These stand in for them and are built into the executable.

| File | What | Licence |
|---|---|---|
| `Inter-Regular.ttf`, `Inter-SemiBold.ttf` | Inter 4.1, unchanged, from the `extras/ttf` folder of the release at github.com/rsms/inter | SIL Open Font License 1.1, `Inter-LICENSE.txt` |
| `BudsSwitchIcons.ttf` | The 22 icons the app uses, cut out of `FluentSystemIcons-Regular.ttf` from github.com/microsoft/fluentui-system-icons | MIT, `FluentSystemIcons-LICENSE.txt` |

The icon file was made with fontTools (`pyftsubset FluentSystemIcons-Regular.ttf --unicodes=... --output-file=BudsSwitchIcons.ttf --no-layout-closure`).
The code points are the right-hand column of the table in `Canvas.Icons`; an icon added there has to be added
to the file the same way.
