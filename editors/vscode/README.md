# Sinew for VS Code

Syntax highlighting for [Sinew](https://github.com/BarPos/Sinew) scripts (`.snw`) and for ```` ```sinew ```` blocks in Markdown and `.snwnb` notebooks, with comment toggling, bracket matching and indentation after `do`, `else` and `case`.

The extension also starts `sinew lsp`, the language server, for errors as you type, completion of names and column names, hover and formatting. It needs `sinew` on `PATH`, or its full path in the `sinew.path` setting. Set `sinew.languageServer.enabled` to `false` to keep only highlighting.

## Install from this folder

```sh
cd editors/vscode
npm install
npx @vscode/vsce package
code --install-extension sinew-0.1.0.vsix
```

Or, after `npm install`, copy the folder to `~/.vscode/extensions/sinew` and restart VS Code.

## Format on save

Formatting goes through the language server, so `"editor.formatOnSave": true` for `[sinew]` files works.

## Other editors

`syntaxes/sinew.tmLanguage.json` is a TextMate grammar. Sublime Text, JetBrains IDEs (through TextMate bundles), Zed, Nova and GitHub's Linguist read the same format. Any editor with an LSP client can run `sinew lsp`; see the [editors page](https://barpos.github.io/Sinew/editors.html).
