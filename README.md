# XIV QoL Plugins

Small quality of life plugins for FFXIV, made for Dalamud (API 15). One link offers all of them.

## Install

1. `/xlsettings` > Experimental > Custom Plugin Repositories: paste the link below, press **+**, then save.

       https://raw.githubusercontent.com/darXx2/XIVPlugins/main/repo.json

2. `/xlplugins`: search for the plugin and install it. Later versions arrive as normal plugin updates.

## Plugins

### Hybrid Camera Toggle

Adds **HCam: On** / **HCam: Off** to the server info bar in the top right corner. A left click turns
[Hybrid Camera](https://github.com/Drahsid/HybridCamera) by Drahsid on or off, the same as typing `/phcam on` or
`/phcam off`. Hybrid Camera has to be installed separately, and the button only shows while it is enabled.

- The setting is remembered and sent to Hybrid Camera again whenever that loads.
- Hybrid Camera does not tell other plugins whether it is on. If you use its own **Enabled** checkbox or type the command
  yourself, the button is wrong until the next click.
- `/phcam off` does not stop Hybrid Camera's two Smart Strafe options. Untick them in `/phcam` if you do not want them
  while it is off.
- To move the button, use `/xlsettings` > Server Info Bar.

### SubResend

Sends the submersibles of your free company back out on their last voyage. The window opens together with the voyage
control panel and shows whether you carry enough repair kits (Magitek Repair Materials), fuel (Ceruleum Tanks) and free
inventory slots, and how many more runs the kits and fuel last.

**Collect, repair and resend** handles every checked submersible: it collects the report, repairs components at 0%
condition and redeploys it on its last route. **Collect only** just collects the reports.

- Commands: `/subresend` opens the window, `/subresend start`, `/subresend collect` and `/subresend stop` control a run.
- Submersibles that are ready are checked automatically. Unchecking one holds until it has been on another voyage or the
  plugin is reloaded.
- Only your own inventory counts, not the saddlebag, retainers or the company chest.
- The kits shown include the wear of the current voyage, which the game only applies when the report is collected.
- Do not run it at the same time as another plugin that operates the voyage control panel, such as AutoRetainer.

The window callbacks and data sheet rows were looked up in [AutoRetainer](https://github.com/PunishXIV/AutoRetainer), the
wear formula in [SubmarineTracker](https://github.com/Infiziert90/SubmarineTracker).

## Add a plugin

1. Make a new folder with a project file of the same name, such as `MyPlugin/MyPlugin.csproj`. Copying
   `HybridCameraToggle` and renaming the folder, the project file and the namespace is the quickest way.
2. Fill in the name, punchline and description in the project file.
3. Push to `main`.

The workflow in `.github/workflows/release.yml` builds each plugin that changed since its last release, publishes it and
updates `repo.json`. Plugins that did not change keep their version. Never edit `repo.json` by hand. The repository must be
public, otherwise Dalamud cannot read the link.
