using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.IO;
using Newtonsoft.Json;
using MessageBox = System.Windows.Forms.MessageBox;
using Tibia.Protobuf.Appearances;
using System.Drawing.Imaging;
using System.Drawing;
using System.Linq;
using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;

namespace Assets_Editor
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public static  string _assetsPath = "";
        public static string _datPath = "";
        public static string _sprPath = "";
        public static ushort ObjectCount { get; set; }
        public static ushort OutfitCount { get; set; }
        public static ushort EffectCount { get; set; }
        public static ushort MissileCount { get; set; }
        public ushort Version { get; set; }

        public static Dictionary<uint, Sprite> sprites = new Dictionary<uint, Sprite>();

        readonly BackgroundWorker worker = new BackgroundWorker();
        public MainWindow()
        {
            InitializeComponent();
            worker.WorkerReportsProgress = true;
            worker.ProgressChanged += Worker_ProgressChanged;
            worker.DoWork += Worker_DoWork;
            worker.RunWorkerCompleted += Worker_Completed;
            this.Loaded += MainWindow_Loaded; // DigiEditor: auto-load dos assets do projeto
        }

        public class Catalog
        {
            public Catalog()
            {
                SpriteType = int.MinValue;
                FirstSpriteid = int.MinValue;
                LastSpriteid = int.MinValue;
                Area = int.MinValue;
                Version = int.MinValue;
            }
            public string Type { get; set; }
            public string File { get; set; }
            [DefaultValue(int.MinValue)]
            public int SpriteType { get; set; }
            [DefaultValue(int.MinValue)]
            public int FirstSpriteid { get; set; }
            [DefaultValue(int.MinValue)]
            public int LastSpriteid { get; set; }
            [DefaultValue(int.MinValue)]
            public int Area { get; set; }
            [DefaultValue(int.MinValue)]
            public int Version { get; set; }
        }
        
        public static List<Catalog> catalog;

        public static Appearances appearances;
        public static List<ShowList> AllSprList = new List<ShowList>();
        public static ConcurrentDictionary<int, MemoryStream> SprLists = new ConcurrentDictionary<int, MemoryStream>();
        public static bool LegacyClient = false;
        public static uint DatSignature { get; set; }
        public static uint SprSignature { get; set; }

        private void LoadCatalogJson()
        {
            using StreamReader r = new StreamReader(_assetsPath + "catalog-content.json");
            string json = r.ReadToEnd();
            var settings = new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Ignore,
                MissingMemberHandling = MissingMemberHandling.Ignore
            };
            catalog = JsonConvert.DeserializeObject<List<Catalog>>(json, settings);
        }

        private void LoadAppearances()
        {
            _datPath = String.Format("{0}{1}", _assetsPath, catalog[0].File);
            if (File.Exists(_datPath) == false)
                return;
            FileStream appStream;
            using (appStream = new FileStream(_datPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                appearances = Tibia.Protobuf.Appearances.Appearances.Parser.ParseFrom(appStream);
                ObjectCount = (ushort)appearances.Object[^1].Id;
                OutfitCount = (ushort)appearances.Outfit[^1].Id;
                EffectCount = (ushort)appearances.Effect[^1].Id;
                MissileCount = (ushort)appearances.Missile[^1].Id;

                ObjectsCount.Content = ObjectCount;
                OutfitsCount.Content = OutfitCount;
                EffectsCount.Content = EffectCount;
                MissilesCount.Content = MissileCount;
            }
        }

        private void LoadLegacyDat()
        {
            LegacyAppearance Dat = new LegacyAppearance();
            Dat.ReadLegacyDat(_datPath);
            DatSignature = Dat.Signature;
            appearances = Dat.Appearances;
            ObjectsCount.Content = Dat.ObjectCount;
            OutfitsCount.Content = Dat.OutfitCount;
            EffectsCount.Content = Dat.EffectCount;
            MissilesCount.Content = Dat.MissileCount;

        }
        private void LoadLegacySpr()
        {
            SpriteLoader Spr = new SpriteLoader();
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Spr.Transparency = (bool)SprTransparent.IsChecked;
            });
            var progressReporter = new Progress<int>(value =>
            {
                worker.ReportProgress(value);
            });
            bool status = Spr.ReadSprites(_sprPath, ref sprites, progressReporter);
            SprSignature = Spr.Signature;
            SprLists = new ConcurrentDictionary<int, MemoryStream>();

            for (uint i = 0; i < sprites.Count; i++)
            {
                SprLists[(int)i] = sprites[i].MemoryStream;
                AllSprList.Add(new ShowList() { Id = i });
            }
        }

        private void SelectAssetsFolder(object sender, RoutedEventArgs e)
        {
            FolderBrowserDialog _assets = new FolderBrowserDialog();
            if (_assets.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                if (!ApplyAssetsPath(_assets.SelectedPath))
                    MessageBox.Show("You have selected a wrong assets path.");
            }
        }

        // DigiEditor: aplica um caminho de assets (catalog+appearances, ou legacy
        // Tibia.dat/.spr). Retorna true se carregou. Reusado pelo browse manual e
        // pelo auto-load do projeto no boot.
        private bool ApplyAssetsPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            if (path.EndsWith("\\") == false)
                path += "\\";
            _assetsPath = path;
            AssetsPath.Text = _assetsPath;

            if (File.Exists(_assetsPath + "catalog-content.json") == true)
            {
                LegacyClient = false;
                LoadCatalogJson();
                LoadAppearances();
                LoadAssets.IsEnabled = true;
                SprTransparent.Visibility = Visibility.Hidden;
                return true;
            }
            else if (File.Exists(_assetsPath + "Tibia.dat") == true && File.Exists(_assetsPath + "Tibia.spr") == true)
            {
                LegacyClient = true;
                _datPath = String.Format("{0}{1}", _assetsPath, "Tibia.dat");
                _sprPath = String.Format("{0}{1}", _assetsPath, "Tibia.spr");
                LoadLegacyDat();
                LoadAssets.IsEnabled = true;
                SprTransparent.Visibility = Visibility.Visible;
                return true;
            }
            return false;
        }

        // DigiEditor: no boot, carrega os assets do projeto automaticamente (sem
        // precisar navegar toda vez). Guardado por try/catch pra nunca travar o boot.
        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var cfg = ProjectConfig.Current;
                if (cfg.AutoLoadOnStartup && !string.IsNullOrEmpty(cfg.ClientAssetsPath)
                    && File.Exists(System.IO.Path.Combine(cfg.ClientAssetsPath, "catalog-content.json")))
                {
                    if (ApplyAssetsPath(cfg.ClientAssetsPath) && LoadAssets.IsEnabled && worker.IsBusy != true)
                        worker.RunWorkerAsync(); // carrega os sprites e abre o editor
                }
            }
            catch { }
        }
        private void Worker_DoWork(object sender, DoWorkEventArgs e)
        {
            if (LegacyClient == false)
                LoadSprSheet();
            else
                LoadLegacySpr();
        }
        private void Worker_ProgressChanged(object sender, ProgressChangedEventArgs e)
        {
            LoadProgress.Value = e.ProgressPercentage;
        }
        private void Worker_Completed(object sender, RunWorkerCompletedEventArgs e)
        {
            if (LegacyClient == false)
            {
                DatEditor datEditor = new DatEditor(appearances);
                datEditor.Show();
            }
            else
            {
                LegacyDatEditor legacyDatEditor = new LegacyDatEditor(appearances);
                legacyDatEditor.Show();
            }
            Hide();
        }
        private void LoadAssets_Click(object sender, RoutedEventArgs e)
        {
            if (worker.IsBusy != true)
            {
                worker.RunWorkerAsync();
            }
        }

        private void GenerateTileSetImageList(Bitmap bitmap, Catalog sheet)
        {
            using Bitmap tileSetImage = new Bitmap(bitmap);
            int tileCount = sheet.LastSpriteid - sheet.FirstSpriteid;
            int sprCount = 0;
            Image tile;

            if (sheet.SpriteType >= 0)
            {
                // DigiEditor: tamanho da celula pela tabela completa (0-35, ate 384x384)
                int tWidth = SpriteSizes.Width(sheet.SpriteType);
                int tHeight = SpriteSizes.Height(sheet.SpriteType);
                int xCols = SpriteSizes.SheetSize / tWidth;
                int yCols = SpriteSizes.SheetSize / tHeight;

                System.Drawing.Size tileSize = new System.Drawing.Size(tWidth, tHeight);
                for (int x = 0; x < yCols; x++)
                {
                    for (int y = 0; y < xCols; y++)
                    {
                        if (sprCount > tileCount)
                            break;

                        tile = new Bitmap(tileSize.Width, tileSize.Height, tileSetImage.PixelFormat);
                        Graphics g = Graphics.FromImage(tile);
                        Rectangle sourceRect = new Rectangle(y * tileSize.Width, x * tileSize.Height, tileSize.Width, tileSize.Height);
                        g.DrawImage(tileSetImage, new Rectangle(0, 0, tileSize.Width, tileSize.Height), sourceRect, GraphicsUnit.Pixel);
                        MemoryStream ms = new MemoryStream();
                        tile.Save(ms, ImageFormat.Png);
                        tile.Dispose();
                        SprLists[sheet.FirstSpriteid + sprCount] = ms;
                        g.Dispose();
                        sprCount++;
                    }
                }

            }
        }

        private void LoadSprSheet()
        {
            int progress = 0;
            SprLists = new ConcurrentDictionary<int, MemoryStream>();
            var options = new ParallelOptions()
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount * 5
            };
            Parallel.ForEach(catalog, options, (spr, state) =>
            {
                if (spr.Type == "sprite")
                {
                    string _sprPath = String.Format("{0}{1}", _assetsPath, spr.File);
                    if (File.Exists(_sprPath))
                    {
                        Bitmap SheetM = LZMA.DecompressFileLZMA(_sprPath);
                        GenerateTileSetImageList(SheetM, spr);
                        SheetM.Dispose();
                    }

                }
                progress++;
                worker.ReportProgress((int)(progress * 100 / catalog.Count));
            });
            for (uint i = 0; i < catalog.Max(r => r.LastSpriteid) + 1; i++)
            {
                AllSprList.Add(new ShowList() { Id = i });
            }
        }
    }
}
