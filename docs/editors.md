---
title: Editors
nav_order: 7
---

# Editors

## VS Code

The extension in [`editors/vscode`](https://github.com/BarPos/Sinew/tree/main/editors/vscode) highlights `.snw` files and ```` ```sinew ```` blocks in Markdown. It also toggles comments with `#`, matches brackets and indents after `do`, `else` and `case`. To install it from a clone of the repository:

```sh
cd editors/vscode
npx @vscode/vsce package
code --install-extension sinew-0.1.0.vsix
```

## Other editors

[`editors/vscode/syntaxes/sinew.tmLanguage.json`](https://github.com/BarPos/Sinew/blob/main/editors/vscode/syntaxes/sinew.tmLanguage.json) is a TextMate grammar, a format that Sublime Text, JetBrains IDEs (through TextMate bundles), Zed and Nova also read.

## Formatting

[`sinew fmt`](reference/cli.md#sinew-fmt) lays out files in the standard style. `sinew fmt -` reads a script on standard input and writes it formatted, so any editor that can pipe the buffer through a command can format on save.
