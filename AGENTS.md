# Sprite ID 0

**Do not change the meaning of sprite ID 0 or remove its guards.** Check the client format first. Applying the legacy rule to modern assets erases real artwork. Applying the modern rule to legacy files fills empty slots with artwork and corrupts sprite references. Keep these rules separate from object IDs, frame indices and temporary package indices.

## Legacy DAT/SPR

**0 is the reserved empty sprite.** An empty DAT slot references 0. Real SPR sprites start at 1. Keep 0 empty during editing, import, export, undo, redo and optimization. Never allocate artwork at 0, shift the first real sprite to 0 or resolve 0 through a modern atlas. Preserve the empty slot in the legacy sprite cache.

## Modern assets

- **0 is a valid, protected sprite ID.** Read it from its catalog sheet like any other sprite. Preserve its pixels and references during preview, editing, compilation, undo, redo and optimization. Keep ID 0 at slot 0 when repacking. Never reuse it as a vacant slot, even when it has no references.
- Keep the replace, clear and swap guards in `SpriteStudioRepositories.cs` and `DatEditor.AssetLists.cs`. Check both ends of a move, including multi-selection. When editing a whole sheet in `SprEditor.xaml.cs`, preserve the original first tile if the sheet starts at 0. Studio's guards alone cannot protect a whole-sheet save.
- `ProjectFiles.cs` creates a transparent first tile for a **new** project. This is a property of that initial sheet. Existing projects can contain visible pixels at 0. A null cache entry can mean the tile has yet to be loaded.
- Keep the missing-image fallback separate from sprite ID 0 in `ModernAssetSet.cs`. Seeding the cache at 0 with a blank hides the real sprite until another tile loads the sheet. Never use a fallback image as proof of transparency.
- Preserve `EmptyDraftSlot` in `DatEditor.Objects.cs`. An object without frame groups gets a transparent 32 × 32 drop target in the editor. Saving only flags preserves the absence of frame groups. An explicit drop of sprite 0 must show and save the real sprite. Keep the draft marker out of saved assets.
- `DatEditor.TextureLayout.cs` fills unassigned slots automatically on save. Reuse a verified transparent tile of the group's size or create one. Use 32 × 32 for a wholly unassigned group. Never substitute 0 for a missing mapping, including OBD imports. Reject incomplete mappings before modifying the project.
- `DatEditor.Optimization.cs` currently treats a single zero reference with no meaningful flags as blank. Check the actual tile before removing such an appearance. Keep the modern zero reference intact in `DatEditor.OptimizeSprites.cs`. Follow the format-specific checks in `DatEditor.Bounds.cs` and `DatEditor.Flatten.cs`.
- AEC and collection exports include the image for each slot, including 0. Import maps images in frame-group order to project IDs. When converting modern assets to legacy in `LegacyAssetExporter.cs`, map visible pixels from modern ID 0 to a real, nonzero legacy sprite.

## Regression checks

In the inspected client, item 451 had no frame groups and no sprite references. Opening it must show an empty drop target. Check that saving flags leaves it without a texture, dropping 0 explicitly preserves the real artwork, and saving a partially filled texture supplies transparent tiles. Check sprite 0 before loading any neighboring tile.

The local Tibia installation at `%LOCALAPPDATA%/Tibia/packages/Tibia/assets` provided a real example. In the inspected version, outfit 1 was the sole user of sprite 0. Its only frame group, `OutfitMoving`, contained one reference, `[0]`. The first 32 × 32 tile had 651 opaque pixels and showed a character with the letters HP. The outfit's shift flag (8, 8) currently prevents the blank-object optimizer from removing it. Client versions can differ. Never hard-code this outfit, flag or pixel count.

Use a disposable copy or fixture with a visible modern tile 0 and a single-slot appearance referencing it. Test with and without flags. Verify the pixels and reference after editing a neighboring tile, undo/redo, saving and reloading, and optimizing with blank removal and sheet rebuilding. Also check a fresh modern project with a transparent first tile and a legacy project with an empty slot 0.

# UI themes

The editor uses application-wide WPF themes. Connect new windows to `EditorWindow` and use shared styles and `{DynamicResource ...}` brushes for new controls. In code, use `SetResourceReference` so open panels, selection states and dynamically created controls follow live changes. See `EditorTheme.cs` and `App.xaml` for the palette and shared resources. Keep artwork, sprite pixels and user-selected canvas colors independent of UI themes.

Reuse existing color roles. Theme JSON stores only overrides of the Light or Dark base. Ignore unknown or incompatible entries individually and fall back to the base for missing roles. Check new UI with both built-ins and a custom theme, including switching while the UI is open.
