---
title: Editors
nav_order: 7
---

# Editors

## VS Code

The extension in [`editors/vscode`](https://github.com/BarPos/Sinew/tree/main/editors/vscode) highlights `.snw` files and ```` ```sinew ```` blocks in Markdown, toggles comments with `#`, matches brackets and indents after `do`, `else` and `case`. It also starts the language server, `sinew lsp`, for errors as you type, completion, hover and formatting. [Notebooks](reference/notebooks.md) (`.snwnb`) open as Markdown, with errors and completion in their code cells. To install it from a clone of the repository:

```sh
cd editors/vscode
npm install
npx @vscode/vsce package
code --install-extension sinew-0.1.0.vsix
```

Settings:

| Setting | Default | What it does |
| --- | --- | --- |
| `sinew.path` | `sinew` | the `sinew` command, or its full path when it is not on `PATH` |
| `sinew.languageServer.enabled` | `true` | turn the language server off and keep only highlighting |

## Language server

`sinew lsp` speaks the Language Server Protocol on standard input and output, so any editor with an LSP client can use it. Point the client at the command `sinew lsp` for files with the `.snw` extension, and for `.snwnb` notebooks if you want their code cells checked. It gives:

- **Errors and warnings as you type.** Each open file is checked as with `sinew check`: syntax, types and units, and column names read from the first lines of CSV files, with relative paths starting from the file's folder. It shows the first error, or the warnings when there is no error.
- **Completion.** Inside a table verb, such as after `where` or in `summarize`, the columns of the table at that point of the pipeline come first, followed by your names and the built-ins. After `|` it offers verbs and functions. After `sales.` it offers the columns of `sales`, and after `r.` the fields of a record.
- **Hover.** The type of a name, the columns of a table, or the type of a column inside a verb, when the checker knows it.
- **Formatting.** The same layout as `sinew fmt`.

For Neovim, with its built-in client:

```lua
vim.filetype.add({ extension = { snw = "sinew" } })
vim.api.nvim_create_autocmd("FileType", {
  pattern = "sinew",
  callback = function()
    vim.lsp.start({ name = "sinew", cmd = { "sinew", "lsp" }, root_dir = vim.fn.getcwd() })
  end,
})
```

For Helix, in `languages.toml`:

```toml
[language-server.sinew]
command = "sinew"
args = ["lsp"]

[[language]]
name = "sinew"
scope = "source.sinew"
file-types = ["snw"]
comment-token = "#"
language-servers = ["sinew"]
```

## AI agents

`sinew mcp` is a [Model Context Protocol](https://modelcontextprotocol.io) server on standard input and output, so AI agents such as Claude Code can write and run Sinew with you. It gives an agent these tools:

| Tool | What it does |
|---|---|
| `sinew_run` | runs code in one session, so names stay bound between calls, and returns what it printed, its value or its error; a chart also comes back as a PNG picture |
| `sinew_check` | checks code for syntax, type and unit errors without running it, knowing the names bound so far |
| `sinew_names` | lists the bound names with their types, units and previews, and the columns of tables |
| `sinew_table` | shows the first rows of a table (20 by default, at most 500) |
| `sinew_docs` | reads a page of this reference, which is built into `sinew` |
| `sinew_reset` | starts a fresh session |

Files are read relative to the folder the server starts in, with that folder's project settings and secrets, as `sinew run` would. The agent can run any code you could, including `save` and `write sql`, so let it run where you would run its scripts yourself.

To add it to Claude Code for one project, run this in the project's folder:

```sh
claude mcp add sinew -- sinew mcp
```

Other clients take the same command in their configuration, usually as `{"command": "sinew", "args": ["mcp"]}` under `mcpServers`.

## Other editors

[`editors/vscode/syntaxes/sinew.tmLanguage.json`](https://github.com/BarPos/Sinew/blob/main/editors/vscode/syntaxes/sinew.tmLanguage.json) is a TextMate grammar, a format that Sublime Text, JetBrains IDEs (through TextMate bundles), Zed and Nova also read.

## Formatting

[`sinew fmt`](reference/cli.md#sinew-fmt) lays out files in the standard style. Editors with the language server format through it; any other editor can pipe the buffer through `sinew fmt -`, which reads a script on standard input and writes it formatted.
