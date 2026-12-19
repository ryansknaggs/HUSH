using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Hush.Dictation;

namespace Hush.Views;

public partial class DictionaryPage : UserControl
{
    private Replacement[] _terms = [];
    internal event Action<Replacement[]>? Changed;

    public DictionaryPage()
    {
        InitializeComponent();
        Heard.MaxLength = Written.MaxLength = Replacement.MaxLength;
    }

    internal void Display(Replacement[] terms)
    {
        _terms = terms;
        Phrases.ItemsSource = terms;
        Placeholder.Visibility = terms.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        var term = new Replacement(Heard.Text.Trim(), Written.Text.Trim());
        if (!term.IsValid())
        {
            Tip.Text = "Enter both phrases using a single line of text.";
            return;
        }

        var others = _terms.Where(r => !r.Heard.Equals(term.Heard, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (others.Length >= Replacement.MaxCount)
        {
            Tip.Text = $"You can save up to {Replacement.MaxCount} phrases.";
            return;
        }
        Tip.Text = others.Length < _terms.Length ? "Phrase updated." : "Phrase added.";
        Changed?.Invoke([term, .. others]);
        Heard.Clear();
        Written.Clear();
        Heard.Focus();
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        var term = (Replacement)((Button)sender).DataContext;
        Changed?.Invoke(_terms.Where(r => r != term).ToArray());
        Tip.Text = "Phrase removed.";
    }
}
