using System.ComponentModel.Composition;
using System.Windows;

namespace CollimationSCT.Plugin.Views;

/// <summary>Exported so that NINA merges the data templates (dock panel and options page).</summary>
[Export(typeof(ResourceDictionary))]
public partial class Templates : ResourceDictionary {
    public Templates() { InitializeComponent(); }
}
