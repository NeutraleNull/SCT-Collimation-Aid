using System.ComponentModel.Composition;
using NINA.Plugin;
using NINA.Plugin.Interfaces;
using NINA.Profile.Interfaces;

namespace CollimationSCT.Plugin;

/// <summary>Plugin manifest. Name/version/description come from Properties/AssemblyInfo.cs.
/// The options page DataTemplate is keyed "SCT-Kollimation_Options" (Views/Templates.xaml).</summary>
[Export(typeof(IPluginManifest))]
public class CollimationSCTPlugin : PluginBase {
    [ImportingConstructor]
    public CollimationSCTPlugin(IProfileService profileService) {
        Settings = new PluginSettings(profileService);
    }

    public PluginSettings Settings { get; }
}
