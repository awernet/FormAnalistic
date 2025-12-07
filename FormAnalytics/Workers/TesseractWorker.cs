using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.OCR;
using Emgu.CV.Structure;
using System;
using System.Text.RegularExpressions;

namespace FormAnalytics.Workers
{
    public class TesseractWorker
    {
        public FormData ExtractFormData(string imagePath)
        {
            var formData = new FormData();

            try
            {
                Console.WriteLine("Загрузка изображения...");
                Mat image = CvInvoke.Imread(imagePath, ImreadModes.Grayscale);

                if (image.IsEmpty)
                {
                    Console.WriteLine("Не удалось загрузить изображение");
                    return formData;
                }

                Console.WriteLine("Предобработка...");
                Mat preprocessed = PreprocessImage(image);

                Console.WriteLine("Извлечение заголовка...");
                Mat headerRegion = ExtractHeaderRegion(preprocessed);

                CvInvoke.Imwrite("debug_header.png", headerRegion);
                Console.WriteLine("Сохранен debug_header.png");

                Console.WriteLine("Инициализация OCR...");
                using (Tesseract ocr = new Tesseract(@"./tessdata", "rus", OcrEngineMode.Default))
                {
                    Console.WriteLine("Распознавание текста...");
                    ocr.SetImage(headerRegion);
                    ocr.Recognize();
                    string headerText = ocr.GetUTF8Text();

                    Console.WriteLine("\n=== Распознанный текст ===");
                    Console.WriteLine(headerText);
                    Console.WriteLine("==========================\n");

                    formData = ParseFormData(headerText);

                    headerRegion.Dispose();
                }

                preprocessed.Dispose();
                image.Dispose();

                Console.WriteLine("Готово!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка: {ex.Message}");
            }

            return formData;
        }

        private Mat PreprocessImage(Mat image)
        {
            Mat binary = new Mat();

            // Простая бинаризация по порогу
            CvInvoke.Threshold(image, binary, 0, 255, ThresholdType.Binary | ThresholdType.Otsu);

            return binary;
        }

        private Mat ExtractHeaderRegion(Mat image)
        {
            int headerHeight = (int)(image.Height * 0.15);
            System.Drawing.Rectangle roi = new System.Drawing.Rectangle(
                0, 0, image.Width, headerHeight);

            Mat headerRegion = new Mat(image, roi);
            return headerRegion.Clone();
        }

        private FormData ParseFormData(string text)
        {
            var data = new FormData();

            Console.WriteLine("--- Парсинг данных ---");

            // Очищаем текст
            text = text.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = text.Split('\n');

            Console.WriteLine($"Найдено строк: {lines.Length}");
            for (int i = 0; i < lines.Length; i++)
            {
                Console.WriteLine($"  [{i}]: {lines[i]}");
            }

            // Ищем номер подразделения
            var deptNumber = Regex.Match(text, @"\b(\d{3,4})\b");
            if (deptNumber.Success)
            {
                data.DepartmentNumber = deptNumber.Groups[1].Value;
                data.Department = data.DepartmentNumber;
                Console.WriteLine($"✓ Номер подразделения: {data.DepartmentNumber}");
            }

            // Ищем ФИО - улучшенные паттерны
            var namePatterns = new[]
            {
                // Паттерн 1: После слова ФИО или руководителя
                @"(?:ФИО|руководителя)[^\n]*?[:\s]+([А-ЯЁ][а-яё]+)\s+([А-ЯЁ][а-яё]+)\s+([А-ЯЁ][а-яё]+)",
                
                // Паттерн 2: Просто три слова с заглавных
                @"([А-ЯЁ][а-яё]{2,})\s+([А-ЯЁ][а-яё]{2,})\s+([А-ЯЁ][а-яё]{4,})",
                
                // Паттерн 3: В отдельной строке
                @"^\s*([А-ЯЁ][а-яё]{2,})\s+([А-ЯЁ][а-яё]{2,})\s+([А-ЯЁ][а-яё]{4,})\s*$"
            };

            foreach (var pattern in namePatterns)
            {
                var match = Regex.Match(text, pattern, RegexOptions.Multiline);
                if (match.Success)
                {
                    string surname = match.Groups[1].Value;
                    string name = match.Groups[2].Value;
                    string patronymic = match.Groups[3].Value;

                    // Проверяем что это не служебные слова
                    string[] excludeWords = { "Наименование", "структурного", "подразделения", "оцениваемого" };
                    bool isValid = true;

                    foreach (var word in excludeWords)
                    {
                        if (surname.Contains(word) || name.Contains(word) || patronymic.Contains(word))
                        {
                            isValid = false;
                            break;
                        }
                    }

                    if (isValid && patronymic.Length >= 5)
                    {
                        data.ManagerName = $"{surname} {name} {patronymic}";
                        Console.WriteLine($"✓ ФИО: {data.ManagerName}");
                        break;
                    }
                }
            }

            Console.WriteLine("----------------------");
            return data;
        }
    }

    public class FormData
    {
        public string Department { get; set; } = string.Empty;
        public string DepartmentNumber { get; set; } = string.Empty;
        public string ManagerName { get; set; } = string.Empty;
    }
}