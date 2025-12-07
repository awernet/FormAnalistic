using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FormAnalytics.Managers;
using FormAnalytics.Models;
using FormAnalytics.Views;
using FormAnalytics.Workers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace FormAnalytics.ViewModels
{
    public partial class MainWindowViewModel : ViewModelBase
    {
        [ObservableProperty]
        private bool _isLoading;
        [ObservableProperty]
        public string _pageIndex;
        [ObservableProperty]
        private string _loadingStatus;
        [ObservableProperty]
        private Form _currentForm;

        public ObservableCollection<Form> AllForms = new ObservableCollection<Form>();

        


        private IReadOnlyList<Question> _questionsList;
        private MainWindow _mainWindow;
        public MainWindowViewModel(MainWindow mainWindow) 
        {
            _mainWindow = mainWindow;
            ReadQuestionsFromFile();//Заполняем вопросы из файла
        }
        public async Task ExecuteAsync(IReadOnlyList<IStorageFile> files, Window parentWindow) {
            
            await Task.Run(async () => {
                IsLoading = true;
                var dispatcher = Avalonia.Threading.Dispatcher.UIThread;
                int index = 0;

                AllForms.Clear();
                TesseractWorker tesseractWorker = new TesseractWorker();
                foreach (var file in files)
                {
                    await dispatcher.InvokeAsync(() =>
                    {
                        LoadingStatus = $"Обработка файла {index + 1} из {files.Count}";
                    });
                    var form = new Form();

                    form.Questions = new ObservableCollection<Question>(
                                _questionsList.Select(q => new Question
                                {
                                    Number = q.Number,
                                    Title = q.Title,
                                    IsAlways = false,
                                    IsOften = false,
                                    IsSometimes = false,
                                    IsRarely = false,
                                    IsNever = false,
                                    IsDifficult = false
                                })
                    );

                    var result = tesseractWorker.ExtractFormData(file.TryGetLocalPath());

                    if (string.IsNullOrEmpty(result.Department))
                        form.Log.Add(new LogMessage("⚠ Структурное подразделение не распознано.", LogMessageType.Error));
                    if (string.IsNullOrEmpty(result.ManagerName))
                        form.Log.Add(new LogMessage("⚠ ФИО руководителя не распознано.", LogMessageType.Error));
                    form.Departament = $"{result.Department}";
                    form.ManagerName = result.ManagerName;

                    OCRWorker oCRWorker = new OCRWorker();
                    oCRWorker.ExtractFormData(file.TryGetLocalPath(),form);

                    AllForms.Add(form);
                    index++;
                }
                IsLoading = false;
            });
            
        }
        private void ReadQuestionsFromFile() {
            string path = Path.Combine(DirectoryManager.Instance.ActiveDirectoryPath, "questions.json");
            string jsonContent = File.ReadAllText(path);
            using (JsonDocument doc = JsonDocument.Parse(jsonContent))
            {
                JsonElement root = doc.RootElement;
                ObservableCollection<Question> questionList = new ObservableCollection<Question>();
                foreach (JsonElement item in root.EnumerateArray())
                {
                    int id = item.GetProperty("id").GetInt32();
                    string title = item.GetProperty("title").GetString()!;

                    questionList.Add(new Question
                    {
                        Number = id,
                        Title = title,
                    });
                }
                _questionsList = questionList;
            }
        }

    }
}
