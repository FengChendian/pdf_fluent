using System;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;

namespace pdf_fluent;

/// <summary>
/// Given a view model, returns the corresponding view if possible.
/// </summary>
public class ViewLocator : IDataTemplate
{
    public Control? Build(object? param)
    {
        return param switch
        {
            null => null,
            DocumentTabViewModel => new PdfDocumentView(),
            SettingsViewModel => new SettingsView(),
            _ => new TextBlock { Text = "Not Found: " + param.GetType().FullName }
        };
    }

    public bool Match(object? data)
    {
        return data is ViewModelBase;
    }
}
