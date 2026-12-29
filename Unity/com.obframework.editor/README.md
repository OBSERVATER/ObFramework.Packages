# ObFramework Editor for Unity

Install the assembled release with the ObFramework CLI. The embedded UPM package includes the shared editor sources. The development source directory alone is incomplete.

Use Unity 2022.3 or newer. The CLI supplies the runtime and analyzers separately. Editor status uses ObFramework.Plugins.Core and Newtonsoft.Json. Define `OBF_NO_EDITOR_STATUS` to compile without status integration.

Open **Tools > OBF > UI** to work with bindings and generate the registry. Configure paths with the CLI. Generated files belong in the game's Assets directory. Preserve those files when removing the package.