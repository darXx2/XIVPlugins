# XIV QoL Plugins

Small quality of life plugins for FFXIV, made for Dalamud (API 15). One link offers all of them.

## Install

1. `/xlsettings` > Experimental > Custom Plugin Repositories: paste the link below, press **+**, then save.

       https://raw.githubusercontent.com/darXx2/XIVPlugins/main/repo.json

2. `/xlplugins`: search for the plugin and install it. Later versions arrive as normal plugin updates.

## Plugins

### Hybrid Camera Toggle

Adds a small floating button that turns [Hybrid Camera](https://github.com/Drahsid/HybridCamera) by Drahsid on or off, the
same as typing `/phcam on` or `/phcam off`. The camera on it is green when Hybrid Camera is on, and grey and crossed out when
it is off. Hybrid Camera has to be installed separately, and the button only shows while it is enabled.

| Do this | Effect |
| --- | --- |
| Left click the button | Turns Hybrid Camera on or off |
| Drag the button | Moves it, unless its position is locked |
| Right click the button | Opens the settings: hide, lock or resize the button, or show a clickable text in the server info bar |
| `/hcam` | Turns Hybrid Camera on or off, also in a macro |
| `/hcam config` | Opens the settings |

- The setting is remembered and sent to Hybrid Camera again whenever that loads.
- Hybrid Camera does not tell other plugins whether it is on. If you use its own **Enabled** checkbox or type `/phcam on` or
  `/phcam off` yourself, the button is wrong until the next click.
- `/phcam off` does not stop Hybrid Camera's two Smart Strafe options. Untick them in `/phcam` if you do not want them
  while it is off.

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
wear formula in [SubmarineTracker](https://github.com/Infiziert90/SubmarineTracker). The fast cutscene skip is based on
[ECommons](https://github.com/NightmareXIV/ECommons), the library behind TextAdvance.
