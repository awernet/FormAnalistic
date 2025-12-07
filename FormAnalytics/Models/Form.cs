using CommunityToolkit.Mvvm.ComponentModel;
using FormAnalytics.ViewModels;
using System.Collections.ObjectModel;

namespace FormAnalytics.Models
{
    public partial class Form : ViewModelBase
    {
        [ObservableProperty]
        private string _departament;
        [ObservableProperty]
        private string _managerName;
        [ObservableProperty]
        private ObservableCollection<Question> _questions = new ObservableCollection<Question>();
        [ObservableProperty]
        private ObservableCollection<LogMessage> _log = new ObservableCollection<LogMessage>();
    }
}
