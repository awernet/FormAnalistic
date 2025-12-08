using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Emgu.CV.Util;
using FormAnalytics.Managers;
using FormAnalytics.Models;
using FormAnalytics.ViewModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FormAnalytics.Workers
{
    public class OCRWorker
    {
        private class CellInfo
        {
            public Rectangle Bounds { get; set; }
            public int Row { get; set; }
            public int Column { get; set; }
            public bool HasContent { get; set; }
        }

        public void ExtractFormData(string filePath, Form form)
        {
            Mat image = CvInvoke.Imread(filePath, ImreadModes.ColorRgb);
            string fileName = Path.GetFileName(filePath);

            if (image.IsEmpty)
            {
                form.Log.Add(new LogMessage("Ошибка: не удалось загрузить изображение!", LogMessageType.Error));
                return;
            }

            // УЛУЧШЕННОЕ выравнивание документа
            Mat alignedImage = AlignDocumentImproved(image, form);
            if (alignedImage == null)
            {
                form.Log.Add(new LogMessage("⚠ Не удалось выровнять документ, используется оригинал", LogMessageType.Warning));
                alignedImage = image.Clone();
            }

            Mat result = alignedImage.Clone();

            // Конвертация в оттенки серого
            Mat gray = new Mat();
            CvInvoke.CvtColor(alignedImage, gray, ColorConversion.Bgr2Gray);

            // Применение размытия
            Mat blurred = new Mat();
            CvInvoke.GaussianBlur(gray, blurred, new Size(5, 5), 0);

            // Бинаризация с адаптивным порогом
            Mat binary = new Mat();
            CvInvoke.Threshold(blurred, binary, 0, 255, ThresholdType.BinaryInv | ThresholdType.Otsu);

            // Морфологические операции
            Mat kernel = CvInvoke.GetStructuringElement(MorphShapes.Rectangle, new Size(3, 3), new Point(-1, -1));
            Mat morphed = new Mat();
            CvInvoke.MorphologyEx(binary, morphed, MorphOp.Close, kernel, new Point(-1, -1), 1, BorderType.Default, new MCvScalar());

            // Обнаружение горизонтальных линий
            int horizontalSize = alignedImage.Width / 30;
            Mat horizontalKernel = CvInvoke.GetStructuringElement(MorphShapes.Rectangle,
                new Size(horizontalSize, 1), new Point(-1, -1));
            Mat horizontalLines = new Mat();
            CvInvoke.Erode(morphed, horizontalLines, horizontalKernel, new Point(-1, -1), 1, BorderType.Default, new MCvScalar());
            CvInvoke.Dilate(horizontalLines, horizontalLines, horizontalKernel, new Point(-1, -1), 1, BorderType.Default, new MCvScalar());

            // Обнаружение вертикальных линий
            int verticalSize = alignedImage.Height / 30;
            Mat verticalKernel = CvInvoke.GetStructuringElement(MorphShapes.Rectangle,
                new Size(1, verticalSize), new Point(-1, -1));
            Mat verticalLines = new Mat();
            CvInvoke.Erode(morphed, verticalLines, verticalKernel, new Point(-1, -1), 1, BorderType.Default, new MCvScalar());
            CvInvoke.Dilate(verticalLines, verticalLines, verticalKernel, new Point(-1, -1), 1, BorderType.Default, new MCvScalar());

            // Объединение линий
            Mat tableStructure = new Mat();
            CvInvoke.Add(horizontalLines, verticalLines, tableStructure);

            // Улучшение структуры
            Mat tableKernel = CvInvoke.GetStructuringElement(MorphShapes.Rectangle, new Size(2, 2), new Point(-1, -1));
            CvInvoke.Dilate(tableStructure, tableStructure, tableKernel, new Point(-1, -1), 1, BorderType.Default, new MCvScalar());

            // Поиск контуров
            VectorOfVectorOfPoint contours = new VectorOfVectorOfPoint();
            Mat hierarchy = new Mat();
            CvInvoke.FindContours(tableStructure, contours, hierarchy, RetrType.External, ChainApproxMethod.ChainApproxSimple);

            // Поиск наибольшего прямоугольного контура (таблицы)
            double maxArea = 0;
            Rectangle largestRect = Rectangle.Empty;
            int largestIndex = -1;

            for (int i = 0; i < contours.Size; i++)
            {
                double area = CvInvoke.ContourArea(contours[i]);
                Rectangle rect = CvInvoke.BoundingRectangle(contours[i]);
                double minArea = (alignedImage.Width * alignedImage.Height) * 0.1;

                if (area > minArea && area > maxArea)
                {
                    double aspectRatio = (double)rect.Width / rect.Height;

                    if (aspectRatio > 0.2 && aspectRatio < 5.0)
                    {
                        maxArea = area;
                        largestRect = rect;
                        largestIndex = i;
                    }
                }
            }

            // Если таблица найдена
            if (!largestRect.IsEmpty && largestIndex >= 0)
            {
                // Создаем маску для области таблицы
                Mat tableMask = new Mat(tableStructure.Size, DepthType.Cv8U, 1);
                tableMask.SetTo(new MCvScalar(0));
                CvInvoke.Rectangle(tableMask, largestRect, new MCvScalar(255), -1);

                // Применяем маску к структуре таблицы
                Mat filteredTableStructure = new Mat();
                CvInvoke.BitwiseAnd(tableStructure, tableMask, filteredTableStructure);

                // Рисуем структуру таблицы
                DrawTableStructure(result, filteredTableStructure);

                // Получаем улучшенные ячейки таблицы
                List<CellInfo> cells = GetImprovedTableCells(filteredTableStructure, binary);

                if (cells.Count > 0)
                {
                    // Группируем ячейки по строкам
                    var rowGroups = cells
                        .GroupBy(c => c.Row)
                        .OrderBy(g => g.Key)
                        .ToList();

                    // Пропускаем заголовок (первую строку)
                    var dataRows = rowGroups.Skip(1).ToList();

                    // СТАТИСТИКА для проверки полноты распознавания
                    int processedQuestions = 0;
                    int questionsWithAnswers = 0;
                    int questionsWithMultipleAnswers = 0;

                    // Обрабатываем каждую строку данных
                    int questionIndex = 0;
                    foreach (var row in dataRows)
                    {
                        // Проверяем, есть ли еще вопросы для заполнения
                        if (questionIndex >= form.Questions.Count)
                        {
                            form.Log.Add(new LogMessage($"⚠ Внимание: обнаружено больше строк ({dataRows.Count}), чем вопросов ({form.Questions.Count})", LogMessageType.Warning));
                            break;
                        }

                        // Сортируем ячейки в строке по столбцам (слева направо)
                        var sortedCells = row.OrderBy(c => c.Column).ToList();

                        // Берем последние 6 столбцов (колонки ответов)
                        var answerCells = sortedCells.TakeLast(6).ToList();

                        if (answerCells.Count == 6)
                        {
                            // Обновляем существующий вопрос
                            Question question = form.Questions[questionIndex];
                            question.IsAlways = answerCells[0].HasContent;
                            question.IsOften = answerCells[1].HasContent;
                            question.IsSometimes = answerCells[2].HasContent;
                            question.IsRarely = answerCells[3].HasContent;
                            question.IsNever = answerCells[4].HasContent;
                            question.IsDifficult = answerCells[5].HasContent;

                            // Подсчитываем количество отмеченных ответов
                            int checkedCount = 0;
                            if (question.IsAlways) checkedCount++;
                            if (question.IsOften) checkedCount++;
                            if (question.IsSometimes) checkedCount++;
                            if (question.IsRarely) checkedCount++;
                            if (question.IsNever) checkedCount++;
                            if (question.IsDifficult) checkedCount++;

                            processedQuestions++;
                            if (checkedCount > 0) questionsWithAnswers++;
                            if (checkedCount > 1) questionsWithMultipleAnswers++;

                            // Проверяем валидность ответов
                            if (checkedCount == 0)
                            {
                                form.Log.Add(new LogMessage($"⚠ Вопрос {question.Number}: Нет ни одного ответа! Обратите внимание.", LogMessageType.Warning));
                            }
                            else if (checkedCount > 1)
                            {
                                form.Log.Add(new LogMessage($"⚠ Вопрос {question.Number}: Отмечено ответов - {checkedCount} (больше чем 1)! Обратите внимание.", LogMessageType.Warning));
                            }

                            // Визуализация на изображении
                            for (int i = 0; i < answerCells.Count; i++)
                            {
                                MCvScalar color = answerCells[i].HasContent
                                    ? new MCvScalar(0, 0, 255)  // Красный - отмечено
                                    : new MCvScalar(0, 255, 0); // Зеленый - пусто

                                CvInvoke.Rectangle(result, answerCells[i].Bounds, color, 2);

                                // Подпись столбца
                                string columnName = GetColumnName(i);
                                CvInvoke.PutText(result, columnName,
                                    new Point(answerCells[i].Bounds.X + 5, answerCells[i].Bounds.Y + 20),
                                    FontFace.HersheySimplex, 0.4, color, 1);
                            }

                            questionIndex++;
                        }

                        // Рисование на изображении результата
                        foreach (var cell in sortedCells)
                        {
                            MCvScalar borderColor = new MCvScalar(200, 200, 200);
                            CvInvoke.Rectangle(result, cell.Bounds, borderColor, 1);
                        }
                    }

                    // ОТЧЕТ О ПОЛНОТЕ РАСПОЗНАВАНИЯ
                    double completionRate = (double)processedQuestions / form.Questions.Count * 100;
                    double answerRate = processedQuestions > 0 ? (double)questionsWithAnswers / processedQuestions * 100 : 0;

                    if (processedQuestions < form.Questions.Count)
                    {
                        form.Log.Add(new LogMessage(
                            $"⚠ АНКЕТА РАСПОЗНАНА НЕ ПОЛНОСТЬЮ: обработано {processedQuestions} из {form.Questions.Count} вопросов ({completionRate:F1}%)",
                            LogMessageType.Warning));
                    }
                    else
                    {
                        form.Log.Add(new LogMessage(
                            $"✓ Анкета распознана полностью: все {processedQuestions} вопросов обработаны",
                            LogMessageType.Info));
                    }

                    if (questionsWithAnswers < processedQuestions)
                    {
                        int unanswered = processedQuestions - questionsWithAnswers;
                        form.Log.Add(new LogMessage(
                            $"⚠ Обнаружено {unanswered} вопросов без ответов ({answerRate:F1}% заполнено)",
                            LogMessageType.Warning));
                    }

                    if (questionsWithMultipleAnswers > 0)
                    {
                        form.Log.Add(new LogMessage(
                            $"⚠ Обнаружено {questionsWithMultipleAnswers} вопросов с множественными ответами",
                            LogMessageType.Warning));
                    }
                }
                else
                {
                    form.Log.Add(new LogMessage("⚠ Не удалось распознать ячейки таблицы", LogMessageType.Warning));
                    form.Log.Add(new LogMessage("⚠ АНКЕТА НЕ РАСПОЗНАНА", LogMessageType.Error));
                }

                // Рисование рамки таблицы
                CvInvoke.Rectangle(result, largestRect, new MCvScalar(0, 0, 255), 3);

                // Рисование углов таблицы
                int cornerSize = 30;
                DrawCorner(result, largestRect.Location, cornerSize, new MCvScalar(255, 165, 0));
                DrawCorner(result, new Point(largestRect.Right, largestRect.Top), cornerSize, new MCvScalar(255, 165, 0));
                DrawCorner(result, new Point(largestRect.Left, largestRect.Bottom), cornerSize, new MCvScalar(255, 165, 0));
                DrawCorner(result, new Point(largestRect.Right, largestRect.Bottom), cornerSize, new MCvScalar(255, 165, 0));

                tableMask.Dispose();
                filteredTableStructure.Dispose();
            }
            else
            {
                form.Log.Add(new LogMessage("⚠ Таблица не найдена! Попробуйте улучшить качество изображения", LogMessageType.Error));
                form.Log.Add(new LogMessage("⚠ АНКЕТА НЕ РАСПОЗНАНА", LogMessageType.Error));

                // Освобождаем ресурсы и возвращаемся
                image.Dispose();
                alignedImage.Dispose();
                result.Dispose();
                gray.Dispose();
                blurred.Dispose();
                binary.Dispose();
                morphed.Dispose();
                kernel.Dispose();
                horizontalKernel.Dispose();
                horizontalLines.Dispose();
                verticalKernel.Dispose();
                verticalLines.Dispose();
                tableKernel.Dispose();
                tableStructure.Dispose();
                contours.Dispose();
                hierarchy.Dispose();
                return;
            }

            // Сохранение результатов
            string outputPath = Path.Combine(DirectoryManager.Instance.TempDirectory, $"{fileName}.jpg");
            CvInvoke.Imwrite(outputPath, result);

            // Освобождение ресурсов
            image.Dispose();
            alignedImage.Dispose();
            result.Dispose();
            gray.Dispose();
            blurred.Dispose();
            binary.Dispose();
            morphed.Dispose();
            kernel.Dispose();
            horizontalKernel.Dispose();
            horizontalLines.Dispose();
            verticalKernel.Dispose();
            verticalLines.Dispose();
            tableKernel.Dispose();
            tableStructure.Dispose();
            contours.Dispose();
            hierarchy.Dispose();
        }

        // УЛУЧШЕННЫЙ метод выравнивания документа - комбинированный подход
        private Mat AlignDocumentImproved(Mat image, Form form)
        {
            try
            {
                // Метод 1: Поиск угла по контуру документа
                double? angleByContour = FindAngleByDocumentContour(image, form);

                // Метод 2: Поиск угла по линиям таблицы
                double? angleByLines = FindAngleByTableLines(image, form);

                // Выбираем наиболее надежный результат
                double? finalAngle = null;

                if (angleByContour.HasValue && angleByLines.HasValue)
                {
                    // Если оба метода дали результат, проверяем их согласованность
                    double diff = Math.Abs(angleByContour.Value - angleByLines.Value);
                    if (diff < 2.0) // Разница меньше 2 градусов - результаты согласованы
                    {
                        finalAngle = angleByContour.Value;//(angleByContour.Value + angleByLines.Value) / 2.0;
                        form.Log.Add(new LogMessage(
                            $"Наклон подтвержден обоими методами: контур={angleByContour.Value:F2}°, линии={angleByLines.Value:F2}°, среднее={finalAngle.Value:F2}°",
                            LogMessageType.Info));
                    }
                    else
                    {
                        // Расхождение - выбираем результат по контуру как более надежный
                        finalAngle = angleByContour.Value;
                        form.Log.Add(new LogMessage(
                            $"Расхождение методов (разница {diff:F2}°), используется угол по контуру: {finalAngle.Value:F2}°",
                            LogMessageType.Warning));
                    }
                }
                else if (angleByContour.HasValue)
                {
                    finalAngle = angleByContour.Value;
                    form.Log.Add(new LogMessage(
                        $"Наклон определен по контуру документа: {finalAngle.Value:F2}°",
                        LogMessageType.Info));
                }
                else if (angleByLines.HasValue)
                {
                    finalAngle = angleByLines.Value;
                    form.Log.Add(new LogMessage(
                        $"Наклон определен по линиям таблицы: {finalAngle.Value:F2}°",
                        LogMessageType.Info));
                }

                // Применяем поворот если угол достаточно большой
                if (finalAngle.HasValue && Math.Abs(finalAngle.Value) > 0.05)
                {
                    PointF center = new PointF(image.Width / 2f, image.Height / 2f);
                    Mat rotationMatrix = new Mat();
                    CvInvoke.GetRotationMatrix2D(center, finalAngle.Value, 1.0, rotationMatrix);

                    // Вычисляем новый размер изображения
                    double radians = Math.Abs(finalAngle.Value) * Math.PI / 180.0;
                    int newWidth = (int)(image.Width * Math.Cos(radians) + image.Height * Math.Sin(radians));
                    int newHeight = (int)(image.Width * Math.Sin(radians) + image.Height * Math.Cos(radians));

                    Mat rotated = new Mat();
                    CvInvoke.WarpAffine(
                        image,
                        rotated,
                        rotationMatrix,
                        new Size(newWidth, newHeight),
                        Inter.Cubic,
                        Warp.Default,
                        BorderType.Constant,
                        new MCvScalar(255, 255, 255)
                    );

                    form.Log.Add(new LogMessage(
                        $"✓ Документ выровнен (поворот на {finalAngle.Value:F2}°)",
                        LogMessageType.Info));

                    rotationMatrix.Dispose();
                    return rotated;
                }
                else if (finalAngle.HasValue)
                {
                    form.Log.Add(new LogMessage(
                        $"✓ Документ почти выровнен (угол {finalAngle.Value:F2}° слишком мал для коррекции)",
                        LogMessageType.Info));
                }

                return null;
            }
            catch (Exception ex)
            {
                form.Log.Add(new LogMessage(
                    $"Ошибка при выравнивании документа: {ex.Message}",
                    LogMessageType.Error));
                return null;
            }
        }

        // Метод 1: Определение угла по контуру всего документа
        private double? FindAngleByDocumentContour(Mat image, Form form)
        {
            try
            {
                Mat gray = new Mat();
                CvInvoke.CvtColor(image, gray, ColorConversion.Bgr2Gray);

                Mat blurred = new Mat();
                CvInvoke.GaussianBlur(gray, blurred, new Size(5, 5), 0);

                // Бинаризация
                Mat binary = new Mat();
                CvInvoke.Threshold(blurred, binary, 0, 255, ThresholdType.Binary | ThresholdType.Otsu);

                // Инвертируем если фон темный
                Mat inverted = new Mat();
                CvInvoke.BitwiseNot(binary, inverted);

                // Морфологическое закрытие для соединения разрывов
                Mat kernel = CvInvoke.GetStructuringElement(MorphShapes.Rectangle, new Size(5, 5), new Point(-1, -1));
                Mat closed = new Mat();
                CvInvoke.MorphologyEx(inverted, closed, MorphOp.Close, kernel, new Point(-1, -1), 2, BorderType.Default, new MCvScalar());

                // Поиск контуров
                VectorOfVectorOfPoint contours = new VectorOfVectorOfPoint();
                Mat hierarchy = new Mat();
                CvInvoke.FindContours(closed, contours, hierarchy, RetrType.External, ChainApproxMethod.ChainApproxSimple);

                // Ищем самый большой прямоугольный контур (документ)
                double maxArea = 0;
                RotatedRect? documentRect = null;

                for (int i = 0; i < contours.Size; i++)
                {
                    double area = CvInvoke.ContourArea(contours[i]);
                    double imageArea = image.Width * image.Height;

                    // Контур должен занимать значительную площадь (минимум 30% изображения)
                    if (area > imageArea * 0.3 && area > maxArea)
                    {
                        RotatedRect rect = CvInvoke.MinAreaRect(contours[i]);

                        // Проверяем что это прямоугольник (aspect ratio разумный)
                        double aspectRatio = Math.Max(rect.Size.Width, rect.Size.Height) /
                                           Math.Min(rect.Size.Width, rect.Size.Height);

                        if (aspectRatio > 1.2 && aspectRatio < 2.0) // Типичное соотношение для A4
                        {
                            maxArea = area;
                            documentRect = rect;
                        }
                    }
                }

                gray.Dispose();
                blurred.Dispose();
                binary.Dispose();
                inverted.Dispose();
                kernel.Dispose();
                closed.Dispose();
                contours.Dispose();
                hierarchy.Dispose();

                if (documentRect.HasValue)
                {
                    double angle = documentRect.Value.Angle;

                    // Нормализуем угол
                    if (documentRect.Value.Size.Width < documentRect.Value.Size.Height)
                    {
                        angle += 90;
                    }

                    // Приводим к диапазону [-45, 45]
                    while (angle > 45) angle -= 90;
                    while (angle < -45) angle += 90;

                    return angle;
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        // Метод 2: Определение угла по линиям таблицы
        private double? FindAngleByTableLines(Mat image, Form form)
        {
            try
            {
                Mat gray = new Mat();
                CvInvoke.CvtColor(image, gray, ColorConversion.Bgr2Gray);

                Mat blurred = new Mat();
                CvInvoke.GaussianBlur(gray, blurred, new Size(3, 3), 0);

                // Обнаружение границ
                Mat edges = new Mat();
                CvInvoke.Canny(blurred, edges, 50, 150, 3);

                // Обнаружение линий
                LineSegment2D[] lines = CvInvoke.HoughLinesP(
                    edges,
                    1,
                    Math.PI / 180,
                    100,
                    100,
                    10
                );

                List<double> horizontalAngles = new List<double>();
                List<double> verticalAngles = new List<double>();

                foreach (var line in lines)
                {
                    double length = Math.Sqrt(
                        Math.Pow(line.P2.X - line.P1.X, 2) +
                        Math.Pow(line.P2.Y - line.P1.Y, 2)
                    );

                    // Только длинные линии
                    if (length < 100) continue;

                    double angle = Math.Atan2(line.P2.Y - line.P1.Y, line.P2.X - line.P1.X) * 180.0 / Math.PI;

                    // Классифицируем как горизонтальные или вертикальные
                    if (Math.Abs(angle) < 45 || Math.Abs(angle) > 135)
                    {
                        // Горизонтальная линия
                        if (angle > 135) angle -= 180;
                        if (angle < -135) angle += 180;
                        horizontalAngles.Add(angle);
                    }
                    else
                    {
                        // Вертикальная линия - конвертируем в эквивалентный горизонтальный угол
                        double hAngle = angle > 0 ? angle - 90 : angle + 90;
                        verticalAngles.Add(hAngle);
                    }
                }

                gray.Dispose();
                blurred.Dispose();
                edges.Dispose();

                // Объединяем все углы
                List<double> allAngles = new List<double>();
                allAngles.AddRange(horizontalAngles);
                allAngles.AddRange(verticalAngles);

                if (allAngles.Count >= 5)
                {
                    allAngles.Sort();
                    double medianAngle = allAngles[allAngles.Count / 2];

                    // Проверяем согласованность
                    double avgDeviation = allAngles.Average(a => Math.Abs(a - medianAngle));

                    if (avgDeviation < 3.0)
                    {
                        return medianAngle;
                    }
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        private string GetColumnName(int index)
        {
            string[] names = { "Всегда", "Часто", "Иногда", "Редко", "Никогда", "Затрудн." };
            return index < names.Length ? names[index] : "";
        }

        private List<CellInfo> GetImprovedTableCells(Mat tableStructure, Mat binaryImage)
        {
            List<CellInfo> cells = new List<CellInfo>();

            VectorOfVectorOfPoint contours = new VectorOfVectorOfPoint();
            Mat hierarchy = new Mat();
            CvInvoke.FindContours(tableStructure, contours, hierarchy, RetrType.List, ChainApproxMethod.ChainApproxSimple);

            List<Point> allPoints = new List<Point>();
            for (int i = 0; i < contours.Size; i++)
            {
                using (VectorOfPoint contour = contours[i])
                {
                    Rectangle rect = CvInvoke.BoundingRectangle(contour);
                    allPoints.Add(new Point(rect.X, rect.Y));
                    allPoints.Add(new Point(rect.X + rect.Width, rect.Y));
                    allPoints.Add(new Point(rect.X, rect.Y + rect.Height));
                    allPoints.Add(new Point(rect.X + rect.Width, rect.Y + rect.Height));
                }
            }

            if (allPoints.Count > 0)
            {
                int tolerance = 10;
                var distinctX = ClusterCoordinates(allPoints.Select(p => p.X).ToList(), tolerance);
                var distinctY = ClusterCoordinates(allPoints.Select(p => p.Y).ToList(), tolerance);

                for (int row = 0; row < distinctY.Count - 1; row++)
                {
                    for (int col = 0; col < distinctX.Count - 1; col++)
                    {
                        Rectangle cellBounds = new Rectangle(
                            distinctX[col],
                            distinctY[row],
                            distinctX[col + 1] - distinctX[col],
                            distinctY[row + 1] - distinctY[row]
                        );

                        if (cellBounds.Width > 40 && cellBounds.Height > 30)
                        {
                            bool hasContent = DetectContentInCell(binaryImage, cellBounds);

                            cells.Add(new CellInfo
                            {
                                Bounds = cellBounds,
                                Row = row,
                                Column = col,
                                HasContent = hasContent
                            });
                        }
                    }
                }
            }

            contours.Dispose();
            hierarchy.Dispose();

            return cells;
        }

        private List<int> ClusterCoordinates(List<int> coordinates, int tolerance)
        {
            if (coordinates.Count == 0) return new List<int>();

            var sorted = coordinates.OrderBy(c => c).ToList();
            List<int> clustered = new List<int> { sorted[0] };

            for (int i = 1; i < sorted.Count; i++)
            {
                if (sorted[i] - clustered.Last() > tolerance)
                {
                    clustered.Add(sorted[i]);
                }
            }

            return clustered;
        }

        // УЛУЧШЕННЫЙ МЕТОД: Детекция с учетом очень слабых карандашных меток
        private bool DetectContentInCell(Mat binaryImage, Rectangle cell)
        {
            try
            {
                // Минимальные отступы для максимального захвата содержимого
                int paddingX = Math.Max(8, cell.Width / 8);
                int paddingY = Math.Max(8, cell.Height / 8);

                Rectangle innerCell = new Rectangle(
                    cell.X + paddingX,
                    cell.Y + paddingY,
                    cell.Width - paddingX * 2,
                    cell.Height - paddingY * 2
                );

                if (innerCell.X < 0 || innerCell.Y < 0 ||
                    innerCell.X + innerCell.Width > binaryImage.Width ||
                    innerCell.Y + innerCell.Height > binaryImage.Height ||
                    innerCell.Width <= 0 || innerCell.Height <= 0)
                {
                    return false;
                }

                Mat cellRegion = new Mat(binaryImage, innerCell);

                // 1. Подсчитываем белые пиксели
                int whitePixels = CvInvoke.CountNonZero(cellRegion);
                double totalPixels = cellRegion.Width * cellRegion.Height;
                double fillRatio = whitePixels / totalPixels;

                // 2. Ищем контуры
                VectorOfVectorOfPoint contours = new VectorOfVectorOfPoint();
                Mat hierarchy = new Mat();
                Mat cellClone = cellRegion.Clone();
                CvInvoke.FindContours(cellClone, contours, hierarchy, RetrType.External, ChainApproxMethod.ChainApproxSimple);

                bool hasSignificantMark = false;
                double largestContourArea = 0;
                double totalContourArea = 0;
                int significantContoursCount = 0;
                int anyContoursCount = 0;

                // Анализируем каждый контур
                for (int i = 0; i < contours.Size; i++)
                {
                    double area = CvInvoke.ContourArea(contours[i]);

                    if (area > 5) // Учитываем даже очень маленькие контуры
                    {
                        anyContoursCount++;
                        totalContourArea += area;
                    }

                    if (area > largestContourArea)
                    {
                        largestContourArea = area;
                    }

                    // ОЧЕНЬ НИЗКИЙ порог для слабых карандашных меток - 1.5% от площади
                    double minArea = totalPixels * 0.015;

                    if (area >= minArea)
                    {
                        significantContoursCount++;

                        // Проверяем компактность
                        Rectangle boundingRect = CvInvoke.BoundingRectangle(contours[i]);
                        double compactness = area / (boundingRect.Width * boundingRect.Height);

                        // ОЧЕНЬ НИЗКИЙ порог компактности
                        if (compactness > 0.08)
                        {
                            hasSignificantMark = true;
                        }
                    }
                }

                contours.Dispose();
                hierarchy.Dispose();
                cellClone.Dispose();
                cellRegion.Dispose();

                // МАКСИМАЛЬНО ЧУВСТВИТЕЛЬНАЯ ЛОГИКА для карандашных меток:
                // Ячейка заполнена если ЛЮБОЕ из условий:
                // 1. Найдена компактная фигура (компактность > 0.08) ИЛИ
                // 2. fillRatio > 1% И контур > 30 пикселей ИЛИ
                // 3. Есть 2+ значимых контура ИЛИ
                // 4. Есть 3+ любых контура И fillRatio > 0.8% ИЛИ
                // 5. Общая площадь всех контуров > 80 пикселей
                return hasSignificantMark ||
                       (fillRatio > 0.01 && largestContourArea > 30) ||
                       (significantContoursCount >= 2) ||
                       (anyContoursCount >= 3 && fillRatio > 0.008) ||
                       (totalContourArea > 80);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void DrawTableStructure(Mat image, Mat tableStructure)
        {
            Mat tableStructure3Channel = new Mat();
            CvInvoke.CvtColor(tableStructure, tableStructure3Channel, ColorConversion.Gray2Bgr);

            Image<Bgr, byte> tableImage = tableStructure3Channel.ToImage<Bgr, byte>();
            for (int y = 0; y < tableImage.Height; y++)
            {
                for (int x = 0; x < tableImage.Width; x++)
                {
                    if (tableImage.Data[y, x, 0] > 128)
                    {
                        tableImage.Data[y, x, 0] = 115;
                        tableImage.Data[y, x, 1] = 7;
                        tableImage.Data[y, x, 2] = 12;
                    }
                }
            }

            CvInvoke.Add(image, tableImage.Mat, image);

            tableStructure3Channel.Dispose();
            tableImage.Dispose();
        }

        private void DrawCorner(Mat image, Point corner, int size, MCvScalar color)
        {
            CvInvoke.Line(image, corner, new Point(corner.X + size, corner.Y), color, 4);
            CvInvoke.Line(image, corner, new Point(corner.X, corner.Y + size), color, 4);
        }
    }
}