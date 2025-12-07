using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using FormAnalytics.ViewModels;

namespace FormAnalytics;

public partial class InitializeWindow : Window
{
    public InitializeWindow()
    {
        var viewmodel = new InitializeWindowViewModel();
        DataContext = viewmodel;
        InitializeComponent();        
    }
}