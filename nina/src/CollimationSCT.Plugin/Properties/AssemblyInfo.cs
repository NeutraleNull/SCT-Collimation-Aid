using System.Reflection;
using System.Runtime.InteropServices;

// Plugin manifest (read by NINA's PluginBase). The GUID must never change.
[assembly: Guid("7e5792c6-1206-4d2c-bf25-5dde13580b58")]
[assembly: AssemblyTitle("SCT-Kollimation")]
[assembly: AssemblyDescription("Collimates Schmidt-Cassegrain telescopes (secondary, and camera tilt with a tilter) from defocused stars across the whole field in the live image.")]
[assembly: AssemblyCompany("NeutraleNull")]
[assembly: AssemblyProduct("SCT-Kollimation")]
[assembly: AssemblyCopyright("Copyright © 2026 NeutraleNull, GPL-3.0")]
// AssemblyVersion / FileVersion come from the MSBuild property Version (release: -p:Version=x.y.z)
[assembly: ComVisible(false)]
[assembly: AssemblyMetadata("MinimumApplicationVersion", "3.2.0.9001")]
[assembly: AssemblyMetadata("License", "GPL-3.0")]
[assembly: AssemblyMetadata("LicenseURL", "https://www.gnu.org/licenses/gpl-3.0.html")]
[assembly: AssemblyMetadata("Repository", "https://github.com/NeutraleNull/SCT-Collimation-Aid")]
[assembly: AssemblyMetadata("Homepage", "https://neutralenull.github.io/SCT-Collimation-Aid/")]
[assembly: AssemblyMetadata("Tags", "Collimation,Schmidt-Cassegrain,SCT,EdgeHD,ACF,Kollimation,Donut,Coma")]
// Shown in N.I.N.A.'s plugin list (markdown); English for the international audience, the panel itself is English or German.
[assembly: AssemblyMetadata("LongDescription", @"Measures from inside- and/or outside-focus donuts across the whole field of a Schmidt-Cassegrain telescope (classic SCT, Meade ACF, Celestron EdgeHD):

- the coma at the sensor centre, i.e. what the secondary screws fix (on a classic SCT also the coma-free point),
- the tilt of the image plane (camera / tilter, factory alignment),
- what the secondary cannot fix: pinched optics, astigmatism from the factory alignment, mirror shift when the primary is moved for focusing, a wrong telescope type or sensor distance.

From the whole field it works out the turns of the three secondary screws in degrees, updated live (and of a camera tilter, if fitted). No need to centre one star exactly: on a classic SCT that alone would have to be within 0.2 mm of the sensor centre.

- With a focuser, the plugin moves to both sides of focus by itself; one side is enough for the coma.
- Shake protection discards frames while the screws are being turned and measures again afterwards.
- A measurement assistant suggests defocus and exposure.
- An HTTP interface allows control from a tablet. It runs beside the Newton and RC collimation plugins.

The panel follows N.I.N.A.'s language (English or German).

**Test version:** tested in simulation only so far.")]
