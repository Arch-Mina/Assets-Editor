using Google.Protobuf;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Tibia.Protobuf.Appearances;
using FolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;

namespace Assets_Editor
{
    public partial class DatEditor
    {
        // assets support everything by default
        // this is used by exporting to legacy spr/dat feature
        static readonly PresetSettings AssetsPreset = new() {
            Extended = true,
            FrameDurations = true,
            FrameGroups = true,
        };

        private List<CatalogTransparency> transparentSheets = [];
        public class CatalogTransparency
        {
            public MainWindow.Catalog Catalog { get; set; }
            public List<uint> SpriteIds { get; set; }
            public byte AlphaValue { get; set; }
            public APPEARANCE_TYPE ObjectType { get; set; }
            public uint ObjectId { get; set; }
            public byte BaseAlpha { get; set; }

            public CatalogTransparency(MainWindow.Catalog catalog, List<uint> spriteIds, byte alphaValue, APPEARANCE_TYPE objectType, uint objectId)
            {
                Catalog = catalog;
                SpriteIds = spriteIds;
                AlphaValue = alphaValue;
                ObjectType = objectType;
                ObjectId = objectId;
            }

            public CatalogTransparency()
            {
            }
        }

        public class LowercaseContractResolver : DefaultContractResolver
        {
            protected override string ResolvePropertyName(string propertyName)
            {
                return propertyName.ToLower();
            }
        }

        private void Compile_Click(object sender, RoutedEventArgs e)
        {
            if (!ImportUnsavedStudioWork())
                return;

            if (IsLegacy)
            {
                OpenLegacyCompileDialog();
                return;
            }

            CompileModern();
        }

        private bool CompileModern()
        {
            try
            {
                return CompileModernAssets();
            }
            catch (Exception ex)
            {
                MainWindow.Log(ex.ToString(), "Error");
                ErrorManager.ShowError(ex.Message);
                return false;
            }
        }

        private bool CompileModernAssets()
        {
            if (!ValidateSpriteSheetCatalog())
            {
                return false;
            }

            File.Copy(System.IO.Path.Combine(MainWindow._assetsPath, "catalog-content.json"), System.IO.Path.Combine(MainWindow._assetsPath, "catalog-content.json-bak"), true);
            File.Copy(MainWindow._datPath, MainWindow._datPath + "-bak", true);
            ProcessTransparentSheets();

            if (!ValidateSpriteSheetCatalog())
            {
                return false;
            }

            try
            {
                foreach (var sheet in MainWindow.catalog)
                {
                    if (sheet.PendingSheetData is not { } data)
                        continue;

                    string targetPath = Path.Combine(MainWindow._assetsPath, sheet.File);
                    string stagedPath = Path.Combine(MainWindow._assetsPath, Path.GetRandomFileName());
                    var stagedFile = new FileStream(stagedPath, FileMode.CreateNew);
                    try
                    {
                        using (stagedFile)
                        {
                            stagedFile.Write(data);
                            stagedFile.Flush(flushToDisk: true);
                        }
                        File.Move(stagedPath, targetPath);
                    }
                    finally
                    {
                        File.Delete(stagedPath);
                    }
                    sheet.PendingSheetData = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string message = $"Could not save the sprite sheets. {ex.Message}";
                MainWindow.Log(message);
                ErrorManager.ShowError(message);
                return false;
            }

            WriteCatalog(MainWindow._assetsPath, MainWindow.catalog);
            using (var output = File.Create(MainWindow._datPath))
                WriteModernAppearances(MainWindow.appearances, output);
            soundSummary?.Save();
            compiledRevision = projectRevision;
            StatusBar.ShowMessage($"Compiled.");
            return true;
        }

        internal static void WriteModernAppearances(Appearances appearances, Stream output)
        {
            // The editor fills gaps with editable placeholders. Only omit them from the saved file.
            var saved = appearances.Clone();
            var items = saved.Object.Where(item =>
                item.FrameGroup.Count != 0 ||
                item.Flags?.CalculateSize() > 0 ||
                item.Name.Length != 0 ||
                item.Description.Length != 0 ||
                item.SpriteData.Count != 0).ToArray();

            saved.Object.Clear();
            saved.Object.AddRange(items);
            saved.WriteTo(output);
        }

        internal static void WriteCatalog(string directory, List<MainWindow.Catalog> catalog)
        {
            using var file = File.CreateText(Path.Combine(directory, "catalog-content.json"));
            var serializer = new JsonSerializer
            {
                Formatting = Formatting.Indented,
                ContractResolver = new LowercaseContractResolver(),
                NullValueHandling = NullValueHandling.Ignore,
                MissingMemberHandling = MissingMemberHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Ignore
            };
            serializer.Serialize(file, catalog);
        }

        private static bool ValidateSpriteSheetCatalog()
        {
            var spriteEntries = MainWindow.catalog
                .Where(catalog => string.Equals(catalog.Type, "sprite", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var entriesWithoutFile = spriteEntries
                .Where(catalog => string.IsNullOrWhiteSpace(catalog.File))
                .ToList();

            if (entriesWithoutFile.Count > 0)
            {
                const int invalidPreviewLimit = 10;
                string invalidPreview = string.Join(
                    Environment.NewLine,
                    entriesWithoutFile
                        .Take(invalidPreviewLimit)
                        .Select(catalog => $"Sprite IDs {catalog.FirstSpriteid}-{catalog.LastSpriteid}"));
                string invalidRemaining = entriesWithoutFile.Count > invalidPreviewLimit
                    ? $"{Environment.NewLine}... and {entriesWithoutFile.Count - invalidPreviewLimit} more."
                    : string.Empty;
                string invalidMessage = $"Compilation stopped because the catalog contains sprite entries without a file name:{Environment.NewLine}{Environment.NewLine}{invalidPreview}{invalidRemaining}";

                MainWindow.Log(invalidMessage);
                ErrorManager.ShowError(invalidMessage);
                return false;
            }

            var duplicateFiles = spriteEntries
                .GroupBy(catalog => catalog.File, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .OrderBy(fileName => fileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (duplicateFiles.Count == 0)
            {
                return true;
            }

            const int previewLimit = 10;
            string preview = string.Join(Environment.NewLine, duplicateFiles.Take(previewLimit));
            string remaining = duplicateFiles.Count > previewLimit
                ? $"{Environment.NewLine}... and {duplicateFiles.Count - previewLimit} more."
                : string.Empty;
            string message = $"Compilation stopped because the catalog contains duplicate spritesheet files:{Environment.NewLine}{Environment.NewLine}{preview}{remaining}";

            MainWindow.Log(message);
            ErrorManager.ShowError(message);
            return false;
        }

        private void CompileLegacy_Click(object sender, RoutedEventArgs e)
        {
            ComppileDialogHost.IsOpen = true;
            CompileBox.IsEnabled = true;
            LoadProgress1.Value = 0;
            LoadProgress2.Value = 0;
            UpdateLegacyProfileDescription();
            UpdateLegacyOutputPathState();
        }

        private void LegacyProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateLegacyProfileDescription();
            UpdateLegacyOutputPathState();
        }

        private void LegacyOutputMode_Changed(object sender, RoutedEventArgs e)
        {
            UpdateLegacyOutputPathState();
        }

        private void LegacyOutputPathPicker_Click(object sender, RoutedEventArgs e)
        {
            using FolderBrowserDialog dialog = new()
            {
                ClientGuid = Globals.GUID_DatEditor5
            };
            dialog.Description = "Select the directory to export Tibia.dat and Tibia.spr.";
            dialog.ShowNewFolderButton = true;

            string currentOutputPath = (C_LegacyOutputPath.Text ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(currentOutputPath) && Directory.Exists(currentOutputPath))
            {
                dialog.SelectedPath = currentOutputPath;
            }
            else if (Directory.Exists(AppContext.BaseDirectory))
            {
                dialog.SelectedPath = AppContext.BaseDirectory;
            }

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                C_LegacyCustomOutput.IsChecked = true;
                C_LegacyOutputPath.Text = dialog.SelectedPath;
            }
        }

        private LegacyAssetExportProfile GetSelectedLegacyProfile()
        {
            return C_LegacyProfile.SelectedItem as LegacyAssetExportProfile ?? LegacyAssetExportProfiles.Get("cip860-extended");
        }

        private string GetLegacyOutputPath()
        {
            string outputPath = C_LegacyCustomOutput.IsChecked == true
                ? (C_LegacyOutputPath.Text ?? string.Empty).Trim()
                : GetDefaultLegacyOutputPath();
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                throw new InvalidOperationException("Select the directory to export Tibia.dat and Tibia.spr.");
            }

            return Path.GetFullPath(outputPath);
        }

        private string GetDefaultLegacyOutputPath()
        {
            var profile = GetSelectedLegacyProfile();
            return Path.Combine(AppContext.BaseDirectory, "legacy-exports", profile.Id);
        }

        private void UpdateLegacyOutputPathState()
        {
            if (C_LegacyOutputPath == null || C_LegacyBrowseOutputPath == null || C_LegacyCustomOutput == null)
            {
                return;
            }

            bool customOutput = C_LegacyCustomOutput.IsChecked == true;
            C_LegacyOutputPath.IsReadOnly = !customOutput;
            C_LegacyBrowseOutputPath.IsEnabled = customOutput;

            if (!customOutput)
            {
                C_LegacyOutputPath.Text = GetDefaultLegacyOutputPath();
            }
        }

        private void UpdateLegacyProfileDescription()
        {
            if (C_LegacyProfileDescription == null)
            {
                return;
            }

            var profile = GetSelectedLegacyProfile();
            C_LegacyProfileDescription.Text = profile.MaxMarketNameLength > 0
                ? $"{profile.Description} Market names are capped at {profile.MaxMarketNameLength} characters."
                : profile.Description;
        }

        private async void CompileLegacy(object sender, RoutedEventArgs e)
        {
            var progress = new Progress<int>(percent =>
            {
                LoadProgress1.Value = percent;
            });

            await ExportLegacy(progress);
        }

        private void CompileToImages_Click(object sender, RoutedEventArgs e)
        {
            CompileToImagesDialogHost.IsOpen = true;
            CompileToImagesBox.IsEnabled = true;
            ImgExportProgress.Value = 0;
            Appearances a = MainWindow.appearances;

            // there is a problem with making this show actual export count
            // a.Object is a list, not map so there is no direct way to iterate through ids unless pre-allocated
            // because of that, this text displays total amount of objects scanned and processed instead
            // for example assets that have 30000 items can have ids as high as 50000
            // this would make the progress text stop at roughly 60%
            // this could be replaced with a progress bar in the future
            ExportItemsProgressText.Text = $"0/{a.Object.Count}";
            ExportOutfitsProgressText.Text = $"0/{a.Outfit.Count}";
            ExportEffectsProgressText.Text = $"0/{a.Effect.Count}";
            ExportMissilesProgressText.Text = $"0/{a.Missile.Count}";

            // controls for exporting
            uint maxItems = a.Object.Max(obj => obj.Id);
            uint maxOutfits = a.Outfit.Max(obj => obj.Id);
            uint maxEffects = a.Effect.Max(obj => obj.Id);
            uint maxMissiles = a.Missile.Max(obj => obj.Id);

            // control for starting id
            ExportItemsMinId.Maximum = (int)maxItems;
            ExportOutfitsMinId.Maximum = (int)maxOutfits;
            ExportEffectsMinId.Maximum = (int)maxEffects;
            ExportMissilesMinId.Maximum = (int)maxMissiles;

            // starting id default values
            ExportItemsMinId.Value = 100;
            ExportOutfitsMinId.Value = 1;
            ExportEffectsMinId.Value = 1;
            ExportMissilesMinId.Value = 1;

            // control for final id
            ExportItemsMaxId.Maximum = (int)maxItems;
            ExportOutfitsMaxId.Maximum = (int)maxOutfits;
            ExportEffectsMaxId.Maximum = (int)maxEffects;
            ExportMissilesMaxId.Maximum = (int)maxMissiles;

            // final id default values
            ExportItemsMaxId.Value = (int)maxItems;
            ExportOutfitsMaxId.Value = (int)maxOutfits;
            ExportEffectsMaxId.Value = (int)maxEffects;
            ExportMissilesMaxId.Value = (int)maxMissiles;
        }

        private async void CompileAsImages(object sender, RoutedEventArgs e)
        {
            // cut max fields if max < min
            (int min, int max) GetMinMax(Xceed.Wpf.Toolkit.IntegerUpDown minControl, Xceed.Wpf.Toolkit.IntegerUpDown maxControl, int defaultValue)
            {
                int min = minControl.Value ?? defaultValue;
                int max = maxControl.Value ?? defaultValue;
                maxControl.Value = Math.Max(min, max); // Ensure max >= min
                return (min, Math.Max(min, max));
            }
            var itemScope = GetMinMax(ExportItemsMinId, ExportItemsMaxId, 100);
            var outfitScope = GetMinMax(ExportOutfitsMinId, ExportOutfitsMaxId, 1);
            var effectScope = GetMinMax(ExportEffectsMinId, ExportEffectsMaxId, 1);
            var missileScope = GetMinMax(ExportMissilesMinId, ExportMissilesMaxId, 1);

            try
            {
                await ExportAsImages(itemScope, outfitScope, effectScope, missileScope);
            }
            finally
            {
                CompileToImagesBox.IsEnabled = true;
            }
        }

        private void ExportAsImageDirectoryPicker_Click(object sender, RoutedEventArgs e)
        {
            using FolderBrowserDialog dialog = new() {
                ClientGuid = Globals.GUID_DatEditor1
            };
            dialog.Description = "Select the directory to export objects.";
            dialog.ShowNewFolderButton = true;

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                MainWindow._imgExportPath = dialog.SelectedPath;
                ExportImageDirectoryTextBox.Text = MainWindow._imgExportPath;
            }
        }

        private async Task ExportAsImages((int min, int max) itemScope, (int min, int max) outfitScope, (int min, int max) effectScope, (int min, int max) missileScope)
        {
            // lock the ui before exporting
            CompileToImagesBox.IsEnabled = false;

            Appearances tmpAppearances = new();

            // access the copy of appearances index
            tmpAppearances = MainWindow.appearances.Clone();
            var tasks = new List<Task>();

            // count the total amount of items to process
            int totalItems = 0;
            if (ExportItemsCheckBox.IsChecked == true) totalItems += tmpAppearances.Object.Count;
            if (ExportOutfitsCheckBox.IsChecked == true) totalItems += tmpAppearances.Outfit.Count;
            if (ExportEffectsCheckBox.IsChecked == true) totalItems += tmpAppearances.Effect.Count;
            if (ExportMissilesCheckBox.IsChecked == true) totalItems += tmpAppearances.Missile.Count;

            // processed items counter
            int processedItems = 0;

            // report progress to the UI
            void ReportProgress()
            {
                int percentage = (int)((double)processedItems / totalItems * 100);
                ImgExportProgress.Value = percentage;
            }

            // helper function to avoid code duplication
            void EnqueueExportTask(bool? isChecked, string subDirectory, IList<Appearance> objects, (int min, int max) scope, Action<string, Appearance> exportAction, Action<int, int> progressUpdateAction)
            {
                if (isChecked == true)
                {
                    tasks.Add(Task.Run(() => {
                        string exportPath = Path.Combine(MainWindow._imgExportPath, subDirectory);
                        Directory.CreateDirectory(exportPath);
                        int totalObjects = objects.Count;
                        int loopProgress = 0;

                        Parallel.ForEach(objects, () => 0, (obj, state, localProgress) =>
                        {
                            if (obj.FrameGroup.Count > 0 && obj.Id >= scope.min && obj.Id <= scope.max)
                            {
                                exportAction(exportPath, obj);
                            }
                            Interlocked.Increment(ref processedItems);
                            localProgress++;
                            Dispatcher.Invoke(() => {
                                int currentProgress = Interlocked.Add(ref loopProgress, 1);
                                progressUpdateAction(currentProgress, totalObjects);
                                ReportProgress();
                            });

                            return localProgress;
                        },
                        localProgress => { /* no final action needed for local progress */ });
                    }));
                }
            }

            // items
            EnqueueExportTask(ExportItemsCheckBox.IsChecked, "items", tmpAppearances.Object, itemScope, ImageExporter.SaveItemAsGIF, (loopProgress, totalObjects) => {
                ExportItemsProgressText.Text = $"{loopProgress}/{totalObjects}";
            });

            // outfits
            EnqueueExportTask(ExportOutfitsCheckBox.IsChecked, "outfits", tmpAppearances.Outfit, outfitScope, ImageExporter.SaveOutfitAsImages, (loopProgress, totalObjects) => {
                ExportOutfitsProgressText.Text = $"{loopProgress}/{totalObjects}";
            });

            // effects
            EnqueueExportTask(ExportEffectsCheckBox.IsChecked, "effects", tmpAppearances.Effect, effectScope, ImageExporter.SaveEffectAsGIF, (loopProgress, totalObjects) => {
                ExportEffectsProgressText.Text = $"{loopProgress}/{totalObjects}";
            });

            // missiles
            EnqueueExportTask(ExportMissilesCheckBox.IsChecked, "missiles", tmpAppearances.Missile, missileScope, ImageExporter.SaveMissileAsGIF, (loopProgress, totalObjects) => {
                ExportMissilesProgressText.Text = $"{loopProgress}/{totalObjects}";
            });

            // Wait for all tasks to complete
            await Task.WhenAll(tasks);

            // close the window after successful export
            CompileToImagesDialogHost.IsOpen = false;
        }

        private async Task ExportLegacy(IProgress<int> progress)
        {
            CompileBox.IsEnabled = false;
            LoadProgress1.Value = 0;
            LoadProgress2.Value = 0;

            try
            {
                var profile = GetSelectedLegacyProfile();
                var outputPath = GetLegacyOutputPath();
                var exporter = new LegacyAssetExporter();
                var sprProgress = new Progress<int>(percent =>
                {
                    LoadProgress2.Value = percent;
                });
                MainWindow.Log($"Exporting legacy assets to '{outputPath}'");

                var result = await exporter.ExportAsync(
                    new LegacyAssetExportOptions
                    {
                        InputPath = MainWindow._assetsPath,
                        OutputPath = outputPath,
                        Profile = profile,
                        Overwrite = true,
                        Backup = true,
                    },
                    new Progress<string>(message => MainWindow.Log(message)),
                    progress,
                    sprProgress);

                await Task.Run(() =>
                {
                    string otfile = Path.Combine(outputPath, "Tibia.otfi");
                    Utils.WritePresetToOtfi(otfile, in AssetsPreset, result.DatPath, result.SprPath, result.Profile.Transparency);
                });

                foreach (var backup in result.Backups)
                {
                    MainWindow.Log($"Created backup '{backup}'");
                }

                if (!string.IsNullOrWhiteSpace(result.ItemFlagOtmlPath))
                {
                    MainWindow.Log($"Created item flag sidecar '{result.ItemFlagOtmlPath}' ({result.ItemFlagOtmlItems} item(s))");
                }

                ComppileDialogHost.IsOpen = false;
            }
            catch (Exception exception)
            {
                ErrorManager.ShowError(exception.Message);
                MainWindow.Log(exception.ToString(), "Error");
            }
            finally
            {
                CompileBox.IsEnabled = true;
            }
        }

        private void SetObjectTransparency(Appearance appearance, byte baseAlpha)
        {
            var existingEntries = transparentSheets.Where(ct => ct.ObjectType == appearance.AppearanceType && ct.ObjectId == appearance.Id).ToList();

            bool add = false;
            if (existingEntries.Any())
            {
                if (baseAlpha != existingEntries.First().BaseAlpha)
                    add = true;

                foreach (var existing in existingEntries)
                {
                    transparentSheets.Remove(existing);
                }
            }
            else
            {
                add = true;
            }

            if (add)
            {
                Dictionary<MainWindow.Catalog, List<uint>> catalogSpriteIdMap = new Dictionary<MainWindow.Catalog, List<uint>>();
                foreach (var frameGroup in appearance.FrameGroup)
                {
                    foreach (uint spriteId in frameGroup.SpriteInfo.SpriteId)
                    {
                        MainWindow.Catalog catalog = GetSheetData(spriteId);

                        if (catalog != null)
                        {
                            if (!catalogSpriteIdMap.TryGetValue(catalog, out List<uint>? value))
                            {
                                value = [];
                                catalogSpriteIdMap[catalog] = value;
                            }

                            value.Add(spriteId);
                        }
                        else
                        {
                            MainWindow.Log("Catalog not found for sprite ID " + spriteId + ".");
                        }
                    }
                }

                foreach (var kvp in catalogSpriteIdMap)
                {
                    MainWindow.Catalog catalog = kvp.Key;
                    List<uint> spriteIds = kvp.Value;

                    CatalogTransparency modification = new()
                    {
                        Catalog = catalog,
                        SpriteIds = spriteIds,
                        AlphaValue = (appearance.Flags.Transparencylevel != null && appearance.Flags.Transparencylevel.HasLevel) ? (byte)appearance.Flags.Transparencylevel.Level : (byte)255,
                        BaseAlpha = baseAlpha,
                        ObjectType = appearance.AppearanceType,
                        ObjectId = appearance.Id
                    };

                    transparentSheets.Add(modification);
                }

            }
        }

        private void ProcessTransparentSheets()
        {
            Dictionary<MainWindow.Catalog, Dictionary<uint, byte>> catalogModifications = new Dictionary<MainWindow.Catalog, Dictionary<uint, byte>>();
            var reservedSpriteSheetFiles = CreateReservedSpriteSheetFileNames();

            foreach (var modification in transparentSheets)
            {
                MainWindow.Catalog catalog = modification.Catalog;

                if (!catalogModifications.ContainsKey(catalog))
                {
                    catalogModifications[catalog] = [];
                }

                foreach (uint spriteId in modification.SpriteIds)
                {
                    catalogModifications[catalog][spriteId] = modification.AlphaValue;
                }
            }

            foreach (var catalogEntry in catalogModifications)
            {
                MainWindow.Catalog catalog = catalogEntry.Key;
                Dictionary<uint, byte> spriteAlphaValues = catalogEntry.Value;
                if (!MainWindow.catalog.Contains(catalog))
                    continue;

                using var bmpImage = catalog.LoadSpriteSheet();
                ChangeSpritesAlpha(bmpImage, spriteAlphaValues, catalog.SpriteType, catalog.FirstSpriteid);
                reservedSpriteSheetFiles.Remove(catalog.File);
                StageSpriteSheet(catalog, bmpImage, reservedSpriteSheetFiles);
            }
            MainWindow.Log("All sprite modifications have been processed.");
        }

        internal static void StageSpriteSheet(MainWindow.Catalog sheet, System.Drawing.Bitmap bitmap)
        {
            StageSpriteSheet(sheet, bitmap, CreateReservedSpriteSheetFileNames());
        }

        private static void StageSpriteSheet(MainWindow.Catalog sheet, System.Drawing.Bitmap bitmap, HashSet<string> reservedSpriteSheetFiles)
        {
            byte[] data = LZMA.EncodeSpriteSheet(bitmap, out string name);
            if (!string.IsNullOrEmpty(sheet.File))
            {
                byte[] currentData = sheet.PendingSheetData ?? File.ReadAllBytes(Path.Combine(MainWindow._assetsPath, sheet.File));
                if (data.AsSpan().SequenceEqual(currentData))
                {
                    reservedSpriteSheetFiles.Add(sheet.File);
                    return;
                }
            }

            sheet.File = ReserveUniqueSpriteSheetFileName(name, reservedSpriteSheetFiles);
            sheet.PendingSheetData = data;
        }

        public MainWindow.Catalog GetSheetData(uint sprId)
        {
            foreach (MainWindow.Catalog sheet in MainWindow.catalog)
            {
                if (string.Equals(sheet.Type, "sprite", StringComparison.OrdinalIgnoreCase) &&
                    sheet.FirstSpriteid <= sprId && sheet.LastSpriteid >= sprId)
                    return sheet;
            }

            return null;
        }

        public void ChangeSpritesAlpha(System.Drawing.Bitmap bmpImage, Dictionary<uint, byte> spriteAlphaValues, int spriteType, int firstSpriteId)
        {
            var layout = GetSpriteLayout(spriteType);
            int spriteWidth = layout.SpriteSizeX;
            int spriteHeight = layout.SpriteSizeY;
            int columnCount = layout.Cols;
            int rowCount = layout.Rows;

            System.Drawing.Bitmap bmpWithAlpha = ConvertToFormat32bppArgb(bmpImage);

            System.Drawing.Imaging.BitmapData bmpData = bmpWithAlpha.LockBits(
                new System.Drawing.Rectangle(0, 0, bmpWithAlpha.Width, bmpWithAlpha.Height),
                System.Drawing.Imaging.ImageLockMode.ReadWrite,
                bmpWithAlpha.PixelFormat
            );

            int bytesPerPixel = System.Drawing.Image.GetPixelFormatSize(bmpWithAlpha.PixelFormat) / 8;
            int height = bmpWithAlpha.Height;
            int stride = bmpData.Stride;
            byte[] pixels = new byte[stride * height];

            Marshal.Copy(bmpData.Scan0, pixels, 0, pixels.Length);

            foreach (var entry in spriteAlphaValues)
            {
                uint spriteId = entry.Key;
                byte newAlpha = entry.Value;

                int spriteIndex = (int)(spriteId - firstSpriteId);
                if (spriteIndex < 0 || spriteIndex >= columnCount * rowCount)
                {
                    continue;
                }

                int row = spriteIndex / columnCount;
                int column = spriteIndex % columnCount;

                System.Drawing.Rectangle spriteRect = new(
                    column * spriteWidth,
                    row * spriteHeight,
                    spriteWidth,
                    spriteHeight
                );

                ChangeAlphaInRegion(pixels, stride, bytesPerPixel, spriteRect, newAlpha);
            }

            Marshal.Copy(pixels, 0, bmpData.Scan0, pixels.Length);

            bmpWithAlpha.UnlockBits(bmpData);

            if (bmpImage != bmpWithAlpha)
            {
                bmpImage.Dispose();
                bmpImage = bmpWithAlpha;
            }
        }

        private void ChangeAlphaInRegion(byte[] pixels, int stride, int bytesPerPixel, System.Drawing.Rectangle region, byte newAlpha)
        {
            for (int y = region.Top; y < region.Bottom; y++)
            {
                int yPos = y * stride;
                for (int x = region.Left; x < region.Right; x++)
                {
                    int position = yPos + x * bytesPerPixel;

                    byte blue = pixels[position];
                    byte green = pixels[position + 1];
                    byte red = pixels[position + 2];
                    byte alpha = pixels[position + 3];
                    if (!(red == 255 && green == 0 && blue == 255) && !(red == 0 && green == 0 && blue == 0 && alpha == 0))
                    {
                        pixels[position + 3] = newAlpha;
                    }
                }
            }
        }

        private System.Drawing.Bitmap ConvertToFormat32bppArgb(System.Drawing.Bitmap bmp)
        {
            if (bmp.PixelFormat == System.Drawing.Imaging.PixelFormat.Format32bppArgb)
                return bmp;

            System.Drawing.Bitmap newBitmap = new(bmp.Width, bmp.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(newBitmap))
            {
                g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
            }
            return newBitmap;
        }
    }
}
