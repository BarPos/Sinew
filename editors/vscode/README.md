# Sinew for VS Code

Syntax highlighting for [Sinew](https://github.com/BarPos/Sinew) scripts (`.snw`) and for ```` ```sinew ```` blocks in Markdown, with comment toggling, bracket matching and indentation after `do`, `else` and `case`.

## Install from this folder

```sh
cd editors/vscode
npx @vscode/vsce package
code --install-extension sinew-0.1.0.vsix
```

Or copy the folder to `~/.vscode/extensions/sinew` and restart VS Code.

## Format on save

`sinew fmt -` reads a script on standard input and writes it formatted. Until the language server is in place, an extension such as "Run on Save" or "Custom Local Formatters" can call it:

```json
"customLocalFormatters.formatters": [
  { "command": "sinew fmt -", "languages": ["sinew"] }
]
```

## Other editors

`syntaxes/sinew.tmLanguage.json` is a TextMate grammar. Sublime Text, JetBrains IDEs (through TextMate bundles), Zed, Nova and GitHub's Linguist read the same format.
