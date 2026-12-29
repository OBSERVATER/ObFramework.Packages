# ObFramework Editor for Godot

Install the assembled release with the ObFramework CLI in a Godot .NET game. Build the game and enable **OBF UI** under **Project Settings > Plugins**. Editor status uses ObFramework.Plugins.Core and Newtonsoft.Json. Define `OBF_NO_EDITOR_STATUS` to compile without status integration.

Use `obf-ui.example.json` as a starting point for your own `obf-ui.json` in the project root. Configure output paths with the CLI. **Project > Tools > OBF: Generate UI** keeps existing window scripts and updates the generated registry. Rebuild the game and assign the exported controls in the Inspector.