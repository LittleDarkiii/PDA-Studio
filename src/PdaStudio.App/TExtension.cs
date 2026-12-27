using System.Windows.Markup;
using PdaStudio.Text;

namespace PdaStudio.App;

/// <summary><c>{app:T 'Deutscher Text'}</c> in XAML: the text in the language of the program.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string german) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(german);
}
