using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FormAnalytics.Managers
{
    public class DirectoryManager
    {
        private static readonly Lazy<DirectoryManager> _instance =
            new Lazy<DirectoryManager>(() => new DirectoryManager());

        public string? ActiveDirectoryPath { get; private set; }
        public string? TempDirectory { get; private set; }

        private DirectoryManager()
        {
            InitializeWorkDirectories();
        }

        public static DirectoryManager Instance => _instance.Value;

        private void InitializeWorkDirectories()
        {
            try
            {
                ActiveDirectoryPath = Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "Data");

                Directory.CreateDirectory(ActiveDirectoryPath);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Не удалось инициализировать рабочие директории", ex);
            }
        }

        public string CreateTempDirectory()
        {
            if (string.IsNullOrEmpty(ActiveDirectoryPath))
                throw new InvalidOperationException("Менеджер директорий не инициализирован");

            try
            {
                string tempDirectoryPath = Path.Combine(
                    ActiveDirectoryPath,
                    Guid.NewGuid().ToString());

                Directory.CreateDirectory(tempDirectoryPath);
                Console.WriteLine($"Создана временная директория: {tempDirectoryPath}");
                TempDirectory = tempDirectoryPath;
                return tempDirectoryPath;
            }
            catch (Exception ex)
            {
                throw new IOException(
                    $"Не удалось создать временную директорию в {ActiveDirectoryPath}", ex);
            }
        }

        public void CleanupTempDirectory()
        {
            try
            {
                if (Directory.Exists(TempDirectory))
                {
                    Directory.Delete(TempDirectory, true);
                }
            }
            catch (Exception ex)
            {
                throw new IOException($"Не удалось очистить директорию: {TempDirectory}", ex);
            }
        }

        // Метод для получения списка файлов в директории
        public IReadOnlyList<string> GetFilesInDirectory(string directoryPath)
        {
            string[] supportedExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" };
            return Directory.GetFiles(directoryPath)
                    .Where(file => supportedExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    .OrderBy(file => file)
                    .ToList();
        }
    }
}
