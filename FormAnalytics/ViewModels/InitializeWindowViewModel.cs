using Emgu.CV;
using System;
using System.Collections.ObjectModel;

namespace FormAnalytics.ViewModels
{
    public partial class InitializeWindowViewModel : ViewModelBase
    {
        public InitializeWindowViewModel() {            
        }
        public ObservableCollection<LogMessage> LogMessages { get; } = new();

        public bool Init()
        {
            LogMessages.Add(new LogMessage("Инициализация...", LogMessageType.Info));
            try
            {
                LogMessages.Add(new LogMessage("Проверка компонентов OpenCV...", LogMessageType.Info));

                // Определение платформы
                string platform = Environment.OSVersion.Platform.ToString();
                string runtimeId = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
                LogMessages.Add(new LogMessage($"Платформа: {platform}, RuntimeId: {runtimeId}", LogMessageType.Info));

                // Проверка наличия нативных библиотек OpenCV
                try
                {
                    string buildInfo = CvInvoke.BuildInformation;
                    LogMessages.Add(new LogMessage("✓ Нативные библиотеки OpenCV загружены", LogMessageType.Info));
                }
                catch (TypeInitializationException ex)
                {
                    LogMessages.Add(new LogMessage($"✗ Ошибка загрузки библиотек OpenCV", LogMessageType.Error));
                    LogMessages.Add(new LogMessage($"Детали: {ex.InnerException?.Message ?? ex.Message}", LogMessageType.Error));

                    // Определяем какой пакет нужен
                    if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                    {
                        LogMessages.Add(new LogMessage("Установите: Emgu.CV.runtime.windows", LogMessageType.Warning));
                    }
                    else if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux))
                    {
                        LogMessages.Add(new LogMessage("Установите: Emgu.CV.runtime.ubuntu-x64", LogMessageType.Warning));
                        LogMessages.Add(new LogMessage("или Emgu.CV.runtime.debian-x64", LogMessageType.Warning));
                        LogMessages.Add(new LogMessage("Также убедитесь, что установлены системные библиотеки:", LogMessageType.Info));
                        LogMessages.Add(new LogMessage("sudo apt-get install libgdiplus libopencv-dev", LogMessageType.Info));
                    }
                    else if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX))
                    {
                        LogMessages.Add(new LogMessage("Установите: Emgu.CV.runtime.osx-x64", LogMessageType.Warning));
                    }

                    return false;
                }
                catch (DllNotFoundException ex)
                {
                    LogMessages.Add(new LogMessage($"✗ Не найдены библиотеки: {ex.Message}", LogMessageType.Error));

                    if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux))
                    {
                        LogMessages.Add(new LogMessage("Выполните: sudo apt-get install libgdiplus libopencv-dev", LogMessageType.Warning));
                    }

                    return false;
                }
                catch (Exception ex)
                {
                    LogMessages.Add(new LogMessage($"✗ Ошибка инициализации OpenCV: {ex.Message}", LogMessageType.Error));
                    return false;
                }

                // Получение информации о сборке OpenCV
                try
                {
                    string buildInfo = CvInvoke.BuildInformation;
                    var lines = buildInfo.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                    string versionLine = Array.Find(lines, line => line.Contains("Version control:") || line.Contains("version"));

                    if (!string.IsNullOrEmpty(versionLine))
                    {
                        LogMessages.Add(new LogMessage($"✓ {versionLine.Trim()}", LogMessageType.Info));
                    }
                    else
                    {
                        LogMessages.Add(new LogMessage("✓ OpenCV инициализирован", LogMessageType.Info));
                    }
                }
                catch (Exception ex)
                {
                    LogMessages.Add(new LogMessage($"⚠ Не удалось получить информацию о версии: {ex.Message}", LogMessageType.Warning));
                }

                // Проверка создания базовых объектов
                try
                {
                    using Mat testMat = new Mat();
                    LogMessages.Add(new LogMessage($"✓ Создание Mat объектов работает", LogMessageType.Info));
                }
                catch (Exception ex)
                {
                    LogMessages.Add(new LogMessage($"✗ Ошибка создания Mat: {ex.Message}", LogMessageType.Error));
                    return false;
                }

                // Проверка базовых операций с изображениями
                try
                {
                    using Mat testMat = new Mat(100, 100, Emgu.CV.CvEnum.DepthType.Cv8U, 3);
                    testMat.SetTo(new Emgu.CV.Structure.MCvScalar(255, 255, 255));

                    using Mat grayMat = new Mat();
                    CvInvoke.CvtColor(testMat, grayMat, Emgu.CV.CvEnum.ColorConversion.Bgr2Gray);

                    LogMessages.Add(new LogMessage("✓ Базовые операции с изображениями работают", LogMessageType.Info));
                }
                catch (Exception ex)
                {
                    LogMessages.Add(new LogMessage($"✗ Ошибка выполнения операций: {ex.Message}", LogMessageType.Error));
                    return false;
                }

                LogMessages.Add(new LogMessage("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━", LogMessageType.Info));
                LogMessages.Add(new LogMessage("✓ Инициализация завершена успешно!", LogMessageType.Info));               
                
            }
            catch (Exception ex)
            {
                LogMessages.Add(new LogMessage($"✗ Критическая ошибка: {ex.Message}", LogMessageType.Error));
                if (ex.InnerException != null)
                {
                    LogMessages.Add(new LogMessage($"Внутренняя ошибка: {ex.InnerException.Message}", LogMessageType.Error));
                }
            }
            return true;
        }
    }
    public class LogMessage
    {
        public LogMessage(string message, LogMessageType messageType)
        {
            Message = message;
            _messageType = messageType;
        }
        public string Message { get; set; }
        private LogMessageType _messageType { get; set; }
        public string MessageType => GetColorFromLogMessageType();

        private string GetColorFromLogMessageType() { 
            return _messageType switch
            {
                LogMessageType.Info => "#000",
                LogMessageType.Warning => "#544114",
                LogMessageType.Error => "#f00",
                _ => "#000"
            };
        }
    }
    public enum LogMessageType
    {
        Info,
        Warning,
        Error
    }
}
