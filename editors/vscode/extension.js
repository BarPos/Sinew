// Starts `sinew lsp` for .snw files: errors as you type, completion of names and columns, hover and formatting.
const vscode = require("vscode");
const { LanguageClient } = require("vscode-languageclient/node");

let client;

function activate(context) {
  const config = vscode.workspace.getConfiguration("sinew");
  if (!config.get("languageServer.enabled", true)) {
    return;
  }

  const command = config.get("path", "sinew");
  client = new LanguageClient(
    "sinew",
    "Sinew",
    { command, args: ["lsp"] },
    {
      documentSelector: [
        { scheme: "file", language: "sinew" },
        { scheme: "untitled", language: "sinew" },
        // notebooks are Markdown files; the server checks their sinew code cells
        { scheme: "file", pattern: "**/*.snwnb" },
      ],
    }
  );
  client.start().catch((error) => {
    vscode.window.showWarningMessage(
      `Sinew: could not start "${command} lsp" (${error.message}). Install sinew or set sinew.path.`
    );
  });
  context.subscriptions.push({ dispose: () => client && client.stop() });
}

function deactivate() {
  return client ? client.stop() : undefined;
}

module.exports = { activate, deactivate };
