using Microsoft.Win32;
using PhotoLocator.BitmapOperations;
using PhotoLocator.Helpers;
using PhotoLocator.Metadata;
using PhotoLocator.PictureFileFormats;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PhotoLocator
{
    public sealed class ImageTransformCommands
    {
        public const string AstroCommandParameter = "Astro";

        private readonly IMainViewModel _mainViewModel;

        private bool HasFileSelected(object? o) => _mainViewModel.SelectedItem is not null && _mainViewModel.SelectedItem.IsFile;

        public ImageTransformCommands(IMainViewModel mainViewModel)
        {
            _mainViewModel = mainViewModel;
        }

        public ICommand RotateLeftCommand => new RelayCommand(async o => await RotateSelectedAsync(270), HasFileSelected);

        public ICommand RotateRightCommand => new RelayCommand(async o => await RotateSelectedAsync(90), HasFileSelected);

        public ICommand Rotate180Command => new RelayCommand(async o => await RotateSelectedAsync(180), HasFileSelected);

        public ICommand Rotate0Command => new RelayCommand(async o =>
        {
            if (MessageBox.Show("This will reset any rotation EXIF data from the selected images. Continue?", "Reset rotation tag", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;
            await RotateSelectedAsync(0);
        }, HasFileSelected);

        private async Task RotateSelectedAsync(int angle)
        {
            await _mainViewModel.WaitForPicturesLoadedAsync();
            var allSelected = _mainViewModel.GetSelectedItems(true).ToArray();
            await _mainViewModel.RunProcessWithProgressBarAsync(async (progressCallback, ct) =>
            {
                progressCallback(-1);
                int i = 0;
                foreach (var item in allSelected)
                {
                    var targetFileName = item.GetProcessedFileName();
                    if (GeneralFileFormatHandler.IsJpegFile(targetFileName))
                    {
                        await JpegTransformations.RotateAsync(item.FullPath, targetFileName, angle, ct);
                    }
                    else if (GeneralFileFormatHandler.CanSave(targetFileName))
                    {
                        var originalOrientation = item.Orientation;
                        try
                        {
                            item.Orientation = (Rotation)(((int)item.Orientation + angle / 90) % 4);
                            var (image, metadata) = await LoadImageWithMetadataAsync(item, ct);
                            GeneralFileFormatHandler.SaveToFile(image, targetFileName, ExifHandler.ResetOrientation(metadata), _mainViewModel.Settings);
                        }
                        catch
                        {
                            item.Orientation = originalOrientation;
                            throw;
                        }
                    }
                    else
                        throw new UserMessageException("Unsupported file format");
                    item.Orientation = Rotation.Rotate0;
                    item.IsChecked = false;
                    progressCallback((double)(++i) / allSelected.Length);
                }
            }, "Rotating...");
        }

        public async Task CropSelectedItemAsync(BitmapSource pictureSource, Rect cropRectangle)
        {
            var selectedItem = _mainViewModel.SelectedItem;
            if (selectedItem is null || !selectedItem.IsFile)
                return;
            await _mainViewModel.RunProcessWithProgressBarAsync(async (progressCallback, ct) =>
            {
                progressCallback(-1);
                await using var pause = _mainViewModel.PauseFileSystemWatcher();
                var targetFileName = selectedItem.GetProcessedFileName();
                var isJpeg = GeneralFileFormatHandler.IsJpegFile(targetFileName);
                if (!isJpeg && GeneralFileFormatHandler.CanSave(targetFileName))
                {
                    var (sourceImage, metadata) = await LoadImageWithMetadataAsync(selectedItem, ct);
                    var cropped = new FloatBitmap(sourceImage, 1).CopyRect(
                        IntMath.Round(cropRectangle.Left), IntMath.Round(cropRectangle.Top), Math.Max(1, IntMath.Round(cropRectangle.Width)), Math.Max(1, IntMath.Round(cropRectangle.Height)));
                    var sourceBitsPerChannel = sourceImage.Format.BitsPerPixel / int.Max(1, sourceImage.Format.Masks.Count);
                    await Task.Run(() => GeneralFileFormatHandler.SaveToFile(
                        sourceBitsPerChannel > 8 ? cropped.ToBitmapSource16(sourceImage.DpiX, sourceImage.DpiY, 1) : cropped.ToBitmapSource(sourceImage.DpiX, sourceImage.DpiY, 1),
                        targetFileName, ExifHandler.PrepareMetadataForProcessedImage(sourceImage.Format, metadata), _mainViewModel.Settings), ct);
                }
                else
                {
                    var sourceFileName = selectedItem.FullPath;
                    if (!isJpeg)
                    {
                        sourceFileName = targetFileName = Path.ChangeExtension(targetFileName, "jpg");
                        if (File.Exists(targetFileName) && MessageBox.Show($"Do you wish to overwrite the file '{Path.GetFileName(targetFileName)}'?", "Crop", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                            return;
                        if (CR3FileFormatHandler.CanLoad(Path.GetExtension(selectedItem.FullPath).ToLowerInvariant()) && selectedItem.Orientation == Rotation.Rotate0)
                        {
                            await CR3FileFormatHandler.ExtractJpegAsync(selectedItem.FullPath, sourceFileName, _mainViewModel.Settings, ct);
                        }
                        else
                        {
                            using var file = await FileHelpers.OpenFileWithRetryAsync(selectedItem.FullPath, ct);
                            await Task.Run(() =>
                            {
                                BitmapMetadata? metadata = null;
                                try
                                {
                                    metadata = ExifHandler.LoadMetadata(file);
                                }
                                catch { } // Ignore if there is no supported metadata
                                GeneralFileFormatHandler.SaveToFile(pictureSource, sourceFileName, metadata, _mainViewModel.Settings);
                            }, ct);
                        }
                    }
                    await JpegTransformations.CropAsync(sourceFileName, targetFileName, cropRectangle, ct);
                }
                await _mainViewModel.AddOrUpdateItemAsync(targetFileName, false, true);
            }, "Cropping...");
        }

        public ICommand LocalContrastCommand => new RelayCommand(async o =>
        {
            LocalContrastViewModel localContrastViewModel;
            BitmapMetadata? metadata;
            var allSelected = _mainViewModel.GetSelectedItems(true).ToArray();
            var selectedItem = _mainViewModel.SelectedItem!;
            using (var cursor = new MouseCursorOverride())
            {
                (var image, metadata) = await Task.Run(() => LoadImageWithMetadataAsync(selectedItem));
                localContrastViewModel = new LocalContrastViewModel()
                {
                    IsAstroModeEnabled = o as string == AstroCommandParameter,
                    SourceBitmap = image,
                    FileName = selectedItem.FullPath,
                };
                if (!localContrastViewModel.TryLoadAdjustments() && localContrastViewModel.IsAstroModeEnabled)
                    localContrastViewModel.IsDualToneModeEnabled = true;
            }
            var window = new LocalContrastView();
            window.Owner = Application.Current.MainWindow;
            window.OkButton.Content = "_Save as...";
            window.DataContext = localContrastViewModel;
            try
            {
                if (window.ShowDialog() is not true)
                    return;
            }
            finally
            {
                window.DataContext = null;
            }
            localContrastViewModel.SaveLastUsedValues();

            metadata = ExifHandler.PrepareMetadataForProcessedImage(localContrastViewModel.SourceBitmap.Format, metadata);
            if (allSelected.Length > 1 &&
                MessageBox.Show($"Apply operation to all {allSelected.Length} selected files and save to JPG?",
                    "Batch process", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                await BatchProcessLocalContrastAsync(localContrastViewModel, metadata, allSelected, selectedItem);
            else
                await SaveProcessedImageAsync(localContrastViewModel, metadata, selectedItem);
        }, HasFileSelected);

        private static async Task<(BitmapSource, BitmapMetadata?)> LoadImageWithMetadataAsync(PictureItemViewModel item, CancellationToken ct = default)
        {
            var image = await item.LoadPreviewAsync(ct, preservePixelFormat: true).ConfigureAwait(false);
            BitmapMetadata? metadata = null;
            try
            {
                metadata = image is BitmapFrame frame ? frame.Metadata as BitmapMetadata : null;
            }
            catch (InvalidOperationException ex) 
            {
                ExceptionHandler.LogException(ex);
            }
            if (image is not null && metadata is not null)
                return (image, metadata);
            try
            {
                using var file = File.OpenRead(item.FullPath);
                var decoder = BitmapDecoder.Create(file, ExifHandler.CreateOptions, BitmapCacheOption.OnLoad);
                metadata = decoder.Frames[0].Metadata as BitmapMetadata;
                image ??= decoder.Frames[0];
            }
            catch (Exception ex)
            {
                if (image is null)
                    throw new UserMessageException(item.ErrorMessage ?? ex.Message, ex);
            }
            if (metadata is null && (item.TimeStamp.HasValue || item.GeoTagPresent))
            {
                metadata = new BitmapMetadata("jpg");
                if (item.TimeStamp.HasValue)
                    ExifHandler.SetDateTaken(metadata, item.TimeStamp.Value);
                if (item.Location is not null)
                    ExifHandler.SetGeotag(metadata, item.Location);
                metadata.Freeze();
            }
            return (image, metadata);
        }

        private async Task SaveProcessedImageAsync(LocalContrastViewModel localContrastViewModel, BitmapMetadata? metadata, PictureItemViewModel selectedItem)
        {
            var dlg = new SaveFileDialog();
            dlg.InitialDirectory = Path.GetDirectoryName(selectedItem.FullPath);
            dlg.FileName = Path.GetFileNameWithoutExtension(selectedItem.Name) + ".jpg";
            dlg.Filter = GeneralFileFormatHandler.SaveImageFilter;
            dlg.DefaultExt = "jpg";
            if (dlg.ShowDialog() is not true)
                return;
            using (new MouseCursorOverride(Cursors.AppStarting))
            {
                await using var pause = _mainViewModel.PauseFileSystemWatcher();
                var sameDir = Path.GetDirectoryName(selectedItem.FullPath) == Path.GetDirectoryName(dlg.FileName);
                await Task.Run(() =>
                {
                    var resultImage = localContrastViewModel.GetResultImage(
                        localContrastViewModel.SourceBitmap?.Format != PixelFormats.Cmyk32 &&
                        GeneralFileFormatHandler.ShouldProduce16bitOutputForFormat(dlg.FileName, _mainViewModel.Settings));
                    GeneralFileFormatHandler.SaveToFile(resultImage, dlg.FileName, metadata, _mainViewModel.Settings);
                });
                if (sameDir)
                    await _mainViewModel.AddOrUpdateItemAsync(dlg.FileName, false, false);
            }
        }

        private async Task BatchProcessLocalContrastAsync(LocalContrastViewModel localContrastViewModel, BitmapMetadata? metadata, PictureItemViewModel[] allSelected, PictureItemViewModel selectedItem)
        {
            await _mainViewModel.RunProcessWithProgressBarAsync((progressCallback, ct) => Task.Run(async () =>
            {
                int i = 0;
                foreach (var item in allSelected)
                {
                    var targetFileName = Path.ChangeExtension(item.GetProcessedFileName(), "jpg");
                    if (item == selectedItem)
                    {
                        GeneralFileFormatHandler.SaveToFile(localContrastViewModel.PreviewPictureSource!, targetFileName, metadata, _mainViewModel.Settings);
                    }
                    else
                    {
                        var (image, itemMetadata) = await LoadImageWithMetadataAsync(item);
                        image = localContrastViewModel.ApplyOperations(image);
                        GeneralFileFormatHandler.SaveToFile(image, targetFileName, 
                            ExifHandler.PrepareMetadataForProcessedImage(image.Format, itemMetadata), _mainViewModel.Settings);
                    }
                    item.IsChecked = false;
                    progressCallback((double)(++i) / allSelected.Length);
                }
            }, ct), "Batch process");
        }

        public ICommand ConvertFileFormatCommand => new RelayCommand(async o =>
        {
            var allSelected = _mainViewModel.GetSelectedItems(true).ToArray();
            if (allSelected.Length == 0)
                return;
            var targetType = o as string ?? throw new ArgumentException("Invalid target type");

            var browser = new System.Windows.Forms.FolderBrowserDialog();
            browser.InitialDirectory = Path.GetDirectoryName(allSelected[0].FullPath)!;
            browser.Description = $"Select target folder for converted {targetType} files";
            browser.UseDescriptionForTitle = true;
            if (browser.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                return;
            var targetDir = browser.SelectedPath;
            var targetIsSourceDir = string.Equals(targetDir, browser.InitialDirectory, StringComparison.OrdinalIgnoreCase);

            await _mainViewModel.RunProcessWithProgressBarAsync(async (progressCallback, ct) =>
            {
                var overwriteAll = false;
                int i = 0;
                foreach (var item in allSelected)
                {
                    var targetFileName = targetIsSourceDir ? Path.ChangeExtension(item.GetProcessedFileName(), targetType)
                        : Path.Combine(targetDir, Path.GetFileNameWithoutExtension(item.Name) + "." + targetType);
                    if (!overwriteAll && File.Exists(targetFileName))
                    {
                        if (MessageBox.Show(App.Current.MainWindow, $"File {targetFileName} already exists. Overwrite all conflicting files?",
                            "Confirm Overwrite All", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                            break;
                        overwriteAll = true;
                    }

                    var sourceType = Path.GetExtension(item.Name).ToLowerInvariant();
                    if (GeneralFileFormatHandler.IsJpegFile(sourceType) && targetType == "jxl")
                    {
                        await Task.Run(() => JpegXlFileFormatHandler.TranscodeToJxl(item.FullPath, targetFileName, null, ct), ct);
                    }
                    else if (CR3FileFormatHandler.CanLoad(sourceType) && targetType == "jpg" && item.Orientation == Rotation.Rotate0)
                    {
                        await Task.Run(() => CR3FileFormatHandler.ExtractJpegAsync(item.FullPath, targetFileName, _mainViewModel.Settings, ct), ct);
                    }
                    else
                    {
                        var (image, itemMetadata) = await LoadImageWithMetadataAsync(item, ct);
                        await Task.Run(() => GeneralFileFormatHandler.SaveToFile(image, targetFileName,
                            ExifHandler.ResetOrientation(itemMetadata), _mainViewModel.Settings), ct);
                    }
                    item.IsChecked = false;
                    progressCallback((double)(++i) / allSelected.Length);
                }
            }, "Convert to " + targetType);
        });

        int _resizeTargetHeight = 2160;

        public ICommand DenoiseCommand => new RelayCommand(async o =>
        {
            var allSelected = _mainViewModel.GetSelectedItems(true).ToArray();
            if (allSelected.Length == 0)
                return;

            if (o is not (string targetDir, string modelPath))
            {
                var defaultModelPath = AiDenoiseOperation.TryFindModelInAppDirectory();
                if (defaultModelPath is null || Directory.GetFileSystemEntries(Path.GetDirectoryName(defaultModelPath)!, "*.onnx").Length > 1)
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = "Select denoiser model",
                        Filter = "ONNX model (*.onnx)|*.onnx",
                        CheckFileExists = true,
                        CheckPathExists = true,
                        InitialDirectory = Path.Combine(AppContext.BaseDirectory, "AI"),
                    };
                    if (dlg.ShowDialog() != true)
                        return;
                    modelPath = dlg.FileName;
                }
                else
                    modelPath = defaultModelPath;

                var browser = new System.Windows.Forms.FolderBrowserDialog();
                browser.InitialDirectory = Path.GetDirectoryName(allSelected[0].FullPath)!;
                browser.Description = "Select target folder for denoised images";
                browser.UseDescriptionForTitle = true;
                if (browser.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return;
                targetDir = browser.SelectedPath;
            }
            var targetIsSourceDir = string.Equals(targetDir, Path.GetDirectoryName(allSelected[0].FullPath), StringComparison.OrdinalIgnoreCase);
            var overwriteAll = targetIsSourceDir;

            await _mainViewModel.RunProcessWithProgressBarAsync(async (progressCallback, ct) =>
            {
                int i = 0;
                foreach (var item in allSelected)
                {
                    var targetFileName = targetIsSourceDir ? item.GetProcessedFileName() : Path.Combine(targetDir, item.Name);
                    if (!GeneralFileFormatHandler.CanSave(targetFileName))
                        targetFileName = Path.ChangeExtension(targetFileName, ".jpg");
                    if (!overwriteAll && File.Exists(targetFileName))
                    {
                        if (MessageBox.Show(App.Current.MainWindow, $"File {targetFileName} already exists. Overwrite all conflicting files?",
                            "Confirm Overwrite All", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                            break;
                        overwriteAll = true;
                    }

                    var (image, itemMetadata) = await LoadImageWithMetadataAsync(item, ct);
                    await Task.Run(() =>
                    {
                        var floatBitmap = new FloatBitmap(image, 1);
                        var sw = Stopwatch.StartNew();
                        var denoiseOperation = new AiDenoiseOperation
                        {
                            SrcBitmap = floatBitmap,
                            DstBitmap = floatBitmap,
                            ModelPath = modelPath,
                            CancellationToken = ct,
                            ProgressCallback = progress => progressCallback((double)(i + progress * 0.95) / allSelected.Length),
                        };
                        denoiseOperation.Apply();
                        Log.Write($"Denoised '{item.Name}' in {sw.Elapsed.TotalSeconds:F1} seconds");

                        var sourceBitsPerChannel = image.Format.BitsPerPixel / int.Max(1, image.Format.Masks.Count);
                        var resultImage = sourceBitsPerChannel > 8 ? floatBitmap.ToBitmapSource16(image.DpiX, image.DpiY, 1) : floatBitmap.ToBitmapSource(image.DpiX, image.DpiY, 1);
                        GeneralFileFormatHandler.SaveToFile(resultImage, targetFileName,
                        ExifHandler.PrepareMetadataForProcessedImage(resultImage.Format, itemMetadata), _mainViewModel.Settings);
                    } , ct);
                    item.IsChecked = false;
                    progressCallback((double)(++i) / allSelected.Length);
                }
            }, "Denoising");
        }, HasFileSelected);

        public ICommand ResizeCommand => new RelayCommand(async o =>
        {
            var allSelected = _mainViewModel.GetSelectedItems(true).ToArray();
            if (allSelected.Length == 0)
                return;

            if (o is not (string targetDir, int newHeight))
            {
                newHeight = 0;
                if (TextInputWindow.Show("New image height (width will be adjusted to keep ratio):", str => int.TryParse(str, CultureInfo.CurrentCulture, out newHeight) && newHeight > 0,
                    "Resize", _resizeTargetHeight.ToString(CultureInfo.CurrentCulture)) is null)
                    return;
                _resizeTargetHeight = newHeight;

                var browser = new System.Windows.Forms.FolderBrowserDialog();
                browser.InitialDirectory = Path.GetDirectoryName(allSelected[0].FullPath)!;
                browser.Description = $"Select target folder for resized images";
                browser.UseDescriptionForTitle = true;
                if (browser.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return;
                targetDir = browser.SelectedPath;
            }

            await _mainViewModel.RunProcessWithProgressBarAsync(async (progressCallback, ct) =>
            {
                var targetIsSourceDir = string.Equals(targetDir, Path.GetDirectoryName(allSelected[0].FullPath), StringComparison.OrdinalIgnoreCase);
                var overwriteAll = targetIsSourceDir;
                var op = new LanczosResizeOperation { FilterFunc = LanczosResizeOperation.Lanczos2, FilterWindow = 2 };
                int i = 0;
                Task? previousSaveTask = null;
                foreach (var item in allSelected)
                {
                    var targetFileName = targetIsSourceDir ? item.GetProcessedFileName() : Path.Combine(targetDir, item.Name);
                    if (!GeneralFileFormatHandler.CanSave(targetFileName))
                        targetFileName = Path.ChangeExtension(targetFileName, ".jpg");
                    if (!overwriteAll && File.Exists(targetFileName))
                    {
                        if (MessageBox.Show(App.Current.MainWindow, $"File {targetFileName} already exists. Overwrite all conflicting files?",
                            "Confirm Overwrite All", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                            break;
                        overwriteAll = true;
                    }

                    var (image, itemMetadata) = await LoadImageWithMetadataAsync(item, ct);

                    var newImage = await Task.Run(() =>
                    {
                        var newWidth = int.Max(1, IntMath.Round(image.PixelWidth * newHeight / (double)image.PixelHeight));
                        var sourceBitsPerChannel = image.Format.BitsPerPixel / int.Max(1, image.Format.Masks.Count);
                        var gamma = sourceBitsPerChannel > 8 ? 1 : FloatBitmap.DefaultMonitorGamma;
                        var floatImage = new FloatBitmap(image, gamma);
                        floatImage = op.Apply(floatImage, newWidth, newHeight, ct);
                        return sourceBitsPerChannel > 8 ? floatImage.ToBitmapSource16(image.DpiX, image.DpiY, gamma) : floatImage.ToBitmapSource(image.DpiX, image.DpiY, gamma);
                    }, ct);

                    await (previousSaveTask ?? Task.CompletedTask);
                    previousSaveTask = Task.Run(() =>
                    {
                        GeneralFileFormatHandler.SaveToFile(newImage, targetFileName, ExifHandler.PrepareMetadataForProcessedImage(image.Format, itemMetadata), _mainViewModel.Settings);
                        item.IsChecked = false;
                    }, ct);
                    progressCallback((double)(i++) / allSelected.Length);
                }
                await (previousSaveTask ?? Task.CompletedTask);
                progressCallback(1);
            }, "Resize");
        });
    }
}
