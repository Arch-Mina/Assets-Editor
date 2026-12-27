# Assets Editor

Assets Editor is an open-source tool designed for modifying and managing client assets for both Tibia 12+ and Tibia 1098.

![Main interface](/Assets%20Editor/Resources/1.PNG)
![Search Window](/Assets%20Editor/Resources/2.PNG)
![OTB Editor](/Assets%20Editor/Resources/3.PNG)
![Sheet Editor](/Assets%20Editor/Resources/4.PNG)
![Import and Export](/Assets%20Editor/Resources/5.gif)
![Dark Mode](/Assets%20Editor/Resources/6.PNG)
![Lua Graphs](/Assets%20Editor/Resources/7.PNG)
![Lua Scripting](/Assets%20Editor/Resources/8.PNG)

### Features

- **Support for Tibia 12+**
- **Support for Tibia 10.98**
- **Object Modification**
- **Create/Copy/Delete Objects**
- **Import and Export**
- **Sprite Sheet Modifications**
- **New Search Window**
- **OTB Editor for Tibia 10.98**
- **Import Manager for Tibia 10.98**
- **Export to spr/dat**
- **Export to outfit/item images**
- **Large spritesheets**
- **Transparent items in spritesheets**
- **Lua support**
- **[Asset Chat](docs/asset-chat.md)** with Codex, GitHub Copilot and local MCP tools

#### Prerequisites

- [.NET 8 Runtime] (release 2.0)
- [.NET 10 Runtime] (main branch)

#### Usage
- Download the latest release from the [Releases](https://github.com/Arch-Mina/Assets-Editor/releases) page.

#### Themes

Open **Themes** from the start window or the DAT editor. Select a built-in theme and choose **New from selected** to create an editable copy. Click a swatch to change a color or use its reset arrow to inherit the base color. **Save and apply** stores your themes and selection in `Settings.json`. **Cancel** reverts the preview.

**Export** and **Import** share one theme as JSON. The file only needs the base and any color overrides. For example, this theme changes just two colors.

```json
{"name":"Harbor","base":"Dark","colors":{"Primary":"#367C92","Window":"#18252D"}}
```

Colors accept `#RRGGBB` or `#AARRGGBB`. Missing, unknown or invalid colors leave the rest of the theme usable.

#### Legacy export

Assets Editor can export modern assets to legacy `.dat/.spr` profiles for 8.60 and 11/15.x clients. See the [legacy export guide](docs/legacy-export.md) for CLI commands, UI output behavior, profile contracts, validation, and `itemFlag.otml` sidecar details.

:sparkles: **Supporting the Project**

If you find this project useful and want to show your appreciation or support, you're welcome to do so through [PayPal](https://paypal.me/SpiderOT?country.x=EG&locale.x=en_US). Your support is entirely optional but greatly appreciated :heart:.
