# ObFramework Editor for Godot

Install the assembled release with the ObFramework CLI in a Godot .NET game. Build the game and enable **OBF UI** under **Project Settings > Plugins**. Editor status uses ObFramework.Plugins.Core and Newtonsoft.Json. Define `OBF_NO_EDITOR_STATUS` to compile without status integration.

Use `obf-ui.example.json` as a starting point for your own `obf-ui.json` in the project root. Configure output paths with the CLI. **Project > Tools > OBF: Generate UI** keeps existing window scripts and updates the generated registry. Rebuild the game and assign the exported controls in the Inspector.

Optional UI CLI commands (`ob ui inspect`, `ob ui bind`, `ob ui generate`, `ob ui validate`) are disabled by default unless project config enables `obf.ui` (`[Plugin:obf.ui] Enabled=true` in `ObFramework/plugins.ini` and not listed in `setup.json` `modules.plugins.disabledBuiltins`). For projects without runtime plugin config, set `OB_ENABLE_UI=1`. Explicit `disabledBuiltins` or `Enabled=false` in project config keeps the CLI module disabled.

With the saved scene open in the running Godot editor, run these commands from the game directory. Use the node paths returned by `inspect` and replace `Caption` with an existing bound label.

```sh
ob ui inspect --json
ob ui bind --spec change.json
ob ui generate
ob ui validate --json
```

For example, `change.json` can update a label's format.

```json
{"operations":[{"op":"set","nodePath":"Caption","format":"Level [{0}]"}]}
```

Use `"dryRun":true` at the top level to preview the edit. By default, a successful bind saves the scene. To reject edits made since a previous inspection, supply its `configHash` as `expectedConfigHash`. Target a specific scene and window with `--scene res://First.tscn --window .`. If multiple editors are running, select one with `--session`. Use `--spec=-` to read JSON from standard input. Failures return nonzero. With `--json`, inspect the `error` field for details.
