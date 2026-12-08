using Microsoft.UI.Xaml.Markup;

namespace BetterRDP.HostApp.Localization;

[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public string Key { get; set; } = "";

    protected override object ProvideValue() => L.Get(Key);
}
