# Assets Editor V3

Assets Editor is an open-source Windows editor for Tibia 12+ assets and legacy Tibia 10.98 DAT/SPR files.

Download the latest build from [Releases](https://github.com/Arch-Mina/Assets-Editor/releases). V3 requires the .NET 10 Desktop Runtime. Release 2.0 uses .NET 8.

## What's new in V3

[Bestiary](#bestiary-editor) · [Proficiencies](#proficiency-editor) · [Sounds](#sound-editor) · [Collections](#sprite-collections) · [Sprite Studio](#sprite-studio) · [Special appearances](#special-meaning-appearances) · [Themes](#user-themes) · [Asset Chat and MCP](#asset-chat-and-mcp-integration)

The examples below use a modern Tibia project. The available tools depend on the client format.

### Bestiary Editor

Open **Window → Bestiary Editor** and search by creature ID or name. Edit the creature's name, difficulty, occurrence and boss status. The outfit preview lets you check colors and addons before saving.

![Bestiary Editor showing the orc shaman's stats and outfit](docs/images/v3/bestiary.png)

### Proficiency Editor

Open **Window → Proficiency Editor** to create a weapon proficiency or duplicate an existing one. Add levels and edit the bonuses available at each level. The **Items** panel shows which weapons use the selected proficiency.

![Sanguine one-handed sword proficiency with bonuses arranged by level and the linked sanguine blade](docs/images/v3/proficiency.png)

### Sound Editor

Open **Window → Sound Editor** to browse clips, effects, ambience, item groups and music. Import OGG files and preview audio on the timeline. In **Item groups**, set how many items must be visible to trigger each loop, then change **Visible items** to hear the result.

Save each entry before switching. Choose **Compile changes** to write saved edits to the sounds folder.

![Sound Editor showing an ambient loop, its waveform and the items that trigger it](docs/images/v3/sound.png)

### Sprite Collections

Select objects in the editor and choose **Add to Collection** to keep their appearances and sprites together. Open **Tools → Assets Collection** to browse outfits, items, effects and missiles. Filter by tag, preview a selection and choose **Import to Project** to reuse it in another project.

![Assets Collection with tagged weapons and a selected sword](docs/images/v3/collections.png)

### Sprite Studio

Open **Tools → Advanced → Sprite Studio** to work with project sprites and external images side by side. Load a folder or split an image into tiles, drag sprites onto a canvas and import the selected tiles into the project. Open **Sheet** to inspect a sprite in its original sheet or export the sheet as PNG.

![Sprite Studio showing the project palette next to a 32 × 32 tile sheet](docs/images/v3/studio.png)

### Special Meaning Appearances

Open **Tools → Advanced → Special Meaning Appearances** to choose which item IDs the client uses for coins, the supply stash, the standard reward chest and other special objects. Enter an ID or pick an item from the list. Check the sprite beside each assignment before saving.

![Special Meaning Appearances with coin, letter, stash and reward chest assignments](docs/images/v3/special.png)

### User Themes

Open **Themes** from the start window or the DAT editor. Choose Light, Dark, Glacier, Sandstone, Midnight, Evergreen or Ember. Select **New from selected** to create an editable copy.

Click a swatch to preview a color or use its reset arrow to inherit the base color. **Save and apply** stores your themes and selection in `Settings.json`. **Cancel** reverts the preview.

![Theme manager previewing Midnight and its interface and audio colors](docs/images/v3/themes.png)

**Export** and **Import** share one theme as JSON. The file only needs the base and any color overrides. For example, this theme changes just two colors.

```json
{"name":"Harbor","base":"Dark","colors":{"Primary":"#367C92","Window":"#18252D"}}
```

Colors accept `#RRGGBB` or `#AARRGGBB`. Missing, unknown or invalid colors leave the rest of the theme usable.

### Asset Chat and MCP integration

Open **Window → Asset Chat** and use the gear icon to sign in with Codex or GitHub Copilot. The editor connects the assistant to the open project automatically through the Model Context Protocol (MCP). You can ask about the current selection, inspect sprite references or propose changes to flags and animation timings.

For example, ask **“Please paint outfit 14 green.”** The assistant can inspect the outfit and recolor its sprites across directions and animation frames while preserving shading and transparency. Review the proposal in chat and choose **Apply** or **Reject**. You can undo applied edits before writing them to disk with **File → Compile**.

![Asset Chat showing Codex recoloring all 36 sprites of outfit 14 green in the DAT editor](docs/images/v3/asset-chat.png)

To connect an external local MCP client, choose **Copy MCP configuration**. The invitation expires after one use or two minutes. The client can read project assets and the current draft. You review its proposed edits in Asset Chat. Choose **Revoke access** or close the project to disconnect it.

See the [Asset Chat guide](docs/asset-chat.md) for prerequisites, provider setup and details about what data is shared.

## More features

- Search, create, copy, edit and delete objects.
- Import and export objects, outfits and item images.
- Edit large sprite sheets and transparent items.
- Use the OTB Editor and Import Manager for Tibia 10.98.
- Automate edits with Lua.

<details>
<summary>Earlier interface screenshots and import/export demo</summary>

![Main interface](/Assets%20Editor/Resources/1.PNG)
![Search Window](/Assets%20Editor/Resources/2.PNG)
![OTB Editor](/Assets%20Editor/Resources/3.PNG)
![Sheet Editor](/Assets%20Editor/Resources/4.PNG)
![Import and Export](/Assets%20Editor/Resources/5.gif)
![Dark Mode](/Assets%20Editor/Resources/6.PNG)
![Lua Graphs](/Assets%20Editor/Resources/7.PNG)
![Lua Scripting](/Assets%20Editor/Resources/8.PNG)

</details>

## Legacy export

Assets Editor can export modern assets to legacy `.dat/.spr` profiles for 8.60 and 11/15.x clients. See the [legacy export guide](docs/legacy-export.md) for CLI commands, UI output behavior, profile contracts, validation, and `itemFlag.otml` sidecar details.

:sparkles: **Supporting the Project**

If you find this project useful and want to show your appreciation or support, you're welcome to do so through [PayPal](https://paypal.me/SpiderOT?country.x=EG&locale.x=en_US). Your support is entirely optional but greatly appreciated :heart:.
