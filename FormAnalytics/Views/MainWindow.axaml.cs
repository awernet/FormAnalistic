using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FormAnalytics.Managers;
using FormAnalytics.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FormAnalytics.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            _viewModel = new MainWindowViewModel(this);
            DataContext = _viewModel;
            InitializeComponent();

            // Инициализация зума
            _currentZoom = 0.1; // 10% реальный зум = 100% отображаемый
            SetupKeyboardNavigation();
            UpdateZoomText();

            // Применяем начальный зум
            ApplyZoomTransform();
        }

        private IReadOnlyList<IStorageFile>? _selectedFiles;
        private IReadOnlyList<string>? _currentFiles;
        private string? _currentDirectory;

        private int currentImageIndex = -1;

        private MainWindowViewModel _viewModel;

        // Переменные для управления зумом и панорамированием
        private double _currentZoom = 0.1; // Стандартный зум 10%
        private const double DisplayZoomFactor = 10.0; // Множитель для отображения
        private const double ZoomStep = 0.01; // Шаг 10% в отображении
        private const double MinZoom = 0.05;  // Отображается как 50%
        private const double MaxZoom = 1.0;   // Отображается как 1000%

        // Переменные для панорамирования
        private bool _isPanning = false;
        private Point _lastPanPosition;
        private Point _imageOffset = new Point(0, 0);
        private Point _startPanOffset = new Point(0, 0);

        // Текущий bitmap для управления памятью
        private Bitmap? _currentBitmap;

        private async Task<IReadOnlyList<IStorageFile>?> SelectImageFilesAsync()
        {
            var fileType = new FilePickerFileType("Images")
            {
                Patterns = new[] { "*.jpeg", "*.jpg", "*.png", "*.bmp" },
                AppleUniformTypeIdentifiers = new[] { "public.image" },
                MimeTypes = new[] { "image/jpeg", "image/png", "image/bmp" }
            };

            var options = new FilePickerOpenOptions
            {
                Title = "Выберите файлы анкет",
                FileTypeFilter = new[] { fileType },
                AllowMultiple = true
            };

            var files = await StorageProvider.OpenFilePickerAsync(options);
            return files?.Count > 0 ? files : null;
        }

        private void SetupKeyboardNavigation()
        {
            this.KeyDown += (sender, e) =>
            {
                switch (e.Key)
                {
                    case Key.Left:
                    case Key.PageUp:
                        ShowPreviousImage();
                        e.Handled = true;
                        break;
                    case Key.Right:
                    case Key.PageDown:
                        ShowNextImage();
                        e.Handled = true;
                        break;
                    case Key.Home:
                        ShowFirstImage();
                        e.Handled = true;
                        break;
                    case Key.End:
                        ShowLastImage();
                        e.Handled = true;
                        break;
                }
            };
        }

        private void ShowFirstImage()
        {
            if (_currentFiles != null && _currentFiles.Count > 0)
            {
                currentImageIndex = 0;
                LoadCurrentImage();
                UpdateNavigationButtons();
            }
        }

        private void ShowLastImage()
        {
            if (_currentFiles != null && _currentFiles.Count > 0)
            {
                currentImageIndex = _currentFiles.Count - 1;
                LoadCurrentImage();
                UpdateNavigationButtons();
            }
        }

        private void ShowPreviousImage()
        {
            if (currentImageIndex > 0)
            {
                currentImageIndex--;
                LoadCurrentImage();
                UpdateNavigationButtons();
            }
        }

        private void ShowNextImage()
        {
            if (_currentFiles == null)
                return;
            if (currentImageIndex < _currentFiles.Count - 1)
            {
                currentImageIndex++;
                LoadCurrentImage();
                UpdateNavigationButtons();
            }
        }

        private void LoadCurrentImage()
        {
            if (_currentFiles != null && currentImageIndex >= 0 && currentImageIndex < _currentFiles.Count)
            {
                try
                {
                    var imagePath = _currentFiles[currentImageIndex];

                    // ОСВОБОЖДАЕМ предыдущее изображение
                    DisposeCurrentBitmap();

                    // Загружаем новое изображение
                    using (var fileStream = new FileStream(imagePath, FileMode.Open, FileAccess.Read))
                    {
                        _currentBitmap = new Bitmap(fileStream);
                        ImageDisplay.Source = _currentBitmap;
                    }

                    // Обновляем информацию об изображении
                    UpdateImageInfo();

                    // Сбрасываем зум к стандартному при загрузке нового изображения
                    ResetZoomAndPan();
                }
                catch (Exception ex)
                {
                    //ShowErrorMessage($"Ошибка загрузки изображения: {ex.Message}");
                }
            }
        }

        private void DisposeCurrentBitmap()
        {
            // Освобождаем текущий bitmap
            if (_currentBitmap != null)
            {
                ImageDisplay.Source = null; // Сначала убираем ссылку из Image
                _currentBitmap.Dispose();
                _currentBitmap = null;
            }

            // Принудительно вызываем сборку мусора для немедленного освобождения памяти
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        private void UpdateImageInfo()
        {
            if (_currentFiles != null && currentImageIndex >= 0 && currentImageIndex < _currentFiles.Count)
            {
                var imagePath = _currentFiles[currentImageIndex].ToString();
                var fileInfo = new FileInfo(imagePath);

                // Проверяем, что элемент существует
                if (ImageInfoText != null)
                {
                    ImageInfoText.Text = $"{Path.GetFileName(imagePath)}\n" +
                                       $"({currentImageIndex + 1} из {_currentFiles.Count}) • " +
                                       $"{(fileInfo.Length / 1024.0):F1} KB • ";
                }
                if (DataContext is MainWindowViewModel viewModel) {
                    viewModel.CurrentForm = viewModel.AllForms[currentImageIndex];
                }
            }
        }

        private void UpdateNavigationButtons()
        {
            // Проверяем, что кнопки инициализированы
            if (PrevButton != null && NextButton != null && _currentFiles != null)
            {
                PrevButton.IsEnabled = currentImageIndex > 0;
                NextButton.IsEnabled = currentImageIndex < _currentFiles.Count - 1;
            }
        }

        // Обработчик закрытия окна для очистки ресурсов
        protected override void OnClosed(EventArgs e)
        {
            DisposeCurrentBitmap();
            base.OnClosed(e);
        }

        #region Button_Click
        private async void OpenButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            DirectoryManager.Instance.CleanupTempDirectory();
            if (DataContext is MainWindowViewModel viewModel)
            {
                _selectedFiles = await SelectImageFilesAsync();

                _currentDirectory = DirectoryManager.Instance.CreateTempDirectory();
                //Тут вызов логики распознования
                await viewModel.ExecuteAsync(_selectedFiles, this);

                _currentFiles = DirectoryManager.Instance.GetFilesInDirectory(_currentDirectory);
                if (_currentFiles.Count > 0)
                {
                    currentImageIndex = 0;
                    LoadCurrentImage();
                }

                UpdateNavigationButtons();
            }
        }

        private async void ScaningButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            //ScanWindow scanWindow = new ScanWindow();
            //await scanWindow.ShowDialog(this);
        }

        private void PrevButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            ShowPreviousImage();
        }

        private void NextButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            ShowNextImage();
        }

        private void ShowAboutButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
        }

        private void GenerateReport_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
        }
        #endregion

        #region Zoom and Pan Functionality

        private void ZoomInButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            ZoomImage(_currentZoom + ZoomStep); // +10% в отображении
        }

        private void ZoomOutButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            ZoomImage(_currentZoom - ZoomStep); // -10% в отображении
        }

        private void ZoomResetButton_Click(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            ResetZoomAndPan();
        }

        private void ImageDisplay_PointerWheelChanged(object sender, PointerWheelEventArgs e)
        {
            if (e.KeyModifiers == KeyModifiers.Control)
            {
                var zoomDelta = e.Delta.Y > 0 ? ZoomStep : -ZoomStep;
                ZoomImage(_currentZoom + zoomDelta);
                e.Handled = true;
            }
        }

        private void ImageDisplay_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(ImageDisplay).Properties.IsLeftButtonPressed)
            {
                _isPanning = true;
                _lastPanPosition = e.GetPosition(ImageScrollViewer);
                _startPanOffset = new Point(ImageScrollViewer.Offset.X, ImageScrollViewer.Offset.Y);
                ImageDisplay.Cursor = new Cursor(StandardCursorType.SizeAll);
                e.Handled = true;
            }
        }

        private void ImageDisplay_PointerMoved(object sender, PointerEventArgs e)
        {
            if (_isPanning)
            {
                var currentPosition = e.GetPosition(ImageScrollViewer);
                var delta = currentPosition - _lastPanPosition;

                ImageScrollViewer.Offset = new Vector(
                    _startPanOffset.X - delta.X,
                    _startPanOffset.Y - delta.Y
                );

                e.Handled = true;
            }
        }

        private void ImageDisplay_PointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                ImageDisplay.Cursor = new Cursor(StandardCursorType.Arrow);
                e.Handled = true;
            }
        }

        private void ZoomImage(double newZoom)
        {
            // Ограничиваем масштаб
            newZoom = Math.Max(MinZoom, Math.Min(MaxZoom, newZoom));

            if (Math.Abs(newZoom - _currentZoom) > 0.001)
            {
                _currentZoom = newZoom;
                ApplyZoomTransform();
                UpdateZoomText();
            }
        }

        private void ApplyZoomTransform()
        {
            // Применяем масштаб к изображению
            ImageDisplay.Width = double.NaN;
            ImageDisplay.Height = double.NaN;

            var scaleTransform = new ScaleTransform(_currentZoom, _currentZoom);
            ImageDisplay.RenderTransform = scaleTransform;

            // Центрируем изображение после изменения масштаба
            Dispatcher.UIThread.Post(() =>
            {
                if (ImageScrollViewer != null &&
                    ImageScrollViewer.Extent.Width > 0 &&
                    ImageScrollViewer.Viewport.Width > 0)
                {
                    var centerX = (ImageScrollViewer.Extent.Width - ImageScrollViewer.Viewport.Width) / 2;
                    var centerY = (ImageScrollViewer.Extent.Height - ImageScrollViewer.Viewport.Height) / 2;

                    ImageScrollViewer.Offset = new Vector(
                        Math.Max(0, centerX),
                        Math.Max(0, centerY)
                    );
                }
            }, Avalonia.Threading.DispatcherPriority.Background);
        }

        private void ResetZoomAndPan()
        {
            _currentZoom = 0.1; // Устанавливаем реальный зум 10% (отображается как 100%)
            ApplyZoomTransform();
            UpdateZoomText();

            // Центрируем изображение
            if (ImageScrollViewer != null)
            {
                ImageScrollViewer.Offset = new Vector(0, 0);
            }
        }

        private void UpdateZoomText()
        {
            // Отображаем 10% как 100%, 20% как 200% и т.д.
            var displayZoom = _currentZoom * DisplayZoomFactor * 100;
            if (ZoomLevelText != null)
            {
                ZoomLevelText.Text = $"{displayZoom:0}%";
            }
        }

        #endregion
    }
}