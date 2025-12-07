using CommunityToolkit.Mvvm.ComponentModel;
using FormAnalytics.ViewModels;

namespace FormAnalytics.Models
{
    public partial class Question : ViewModelBase
    {
        [ObservableProperty]
        private int _number;
        [ObservableProperty]
        private string _title;
        [ObservableProperty]
        private bool _isAlways;
        [ObservableProperty]
        private bool _isOften;
        [ObservableProperty]
        private bool _isSometimes;
        [ObservableProperty]
        private bool _isRarely;
        [ObservableProperty]
        private bool _isNever;
        [ObservableProperty]
        private bool _isDifficult;
    }
}
