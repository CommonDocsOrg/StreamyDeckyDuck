# Third-party notices

StreamyDeckyDuck is licensed under [GPL-3.0](LICENSE). This repository does not contain the libraries below: NuGet downloads
them when it is built, and the built app then includes them. They keep their own licenses, which are in the `licenses` folder.
If you share a built copy, include this file, `LICENSE` and that folder. The build puts all three beside the program.

## In the built app

| Component | License | Copyright | Source |
| --- | --- | --- | --- |
| StreamDeckSharp 11.0.0-beta.3, OpenMacroBoard.SDK 11.0.0-beta.3 | [MIT](licenses/StreamDeckSharp-MIT.txt) | 2017 Christian Franzl; bitOxide 2018 - 2026 | [StreamDeckSharp](https://github.com/OpenMacroBoard/StreamDeckSharp) |
| HidSharp 2.6.4 | [Apache-2.0](licenses/HidSharp-Apache-2.0.txt) | 2010-2025 James F. Bellinger | [HidSharp](https://software.seekye.com/hidsharp) |
| LibreHardwareMonitorLib 0.9.6 | [MPL-2.0](licenses/MPL-2.0.txt) | LibreHardwareMonitor and contributors | [3d331e3](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/3d331e3370efb858411f19511373eff65a218701) |
| BlackSharp.Core 1.0.7 | [MPL-2.0](licenses/MPL-2.0.txt) | Florian K. | [c70b735](https://github.com/Blacktempel/BlackSharp/tree/c70b735c6cec123ee8a046ac4a0bc6c606f52cf0) |
| DiskInfoToolkit 1.1.2 | [MPL-2.0](licenses/MPL-2.0.txt) | Florian K. | [25319ea](https://github.com/Blacktempel/DiskInfoToolkit/tree/25319eae5781e75bcf141e844ceab2afe94d40ea) |
| RAMSPDToolkit-NDD 1.4.2 | [MPL-2.0](licenses/MPL-2.0.txt) | Florian K. | [3b47b96](https://github.com/Blacktempel/RAMSPDToolkit/tree/3b47b960e0830fef344624ad5e389675d5f0a1ce) |
| Mono.Posix.NETStandard 1.0.0, with MonoPosixHelper | [MIT, and minizip and zlib under the zlib license](licenses/Mono-LICENSE.txt) | Microsoft Corporation, Xamarin and Mono contributors | [mono](https://github.com/mono/mono) |
| System.IO.Ports 10.0.3, System.Management 10.0.2, System.ServiceProcess.ServiceController 10.0.2, System.CodeDom 10.0.2, System.Diagnostics.EventLog 10.0.2, System.IO.FileSystem.AccessControl 5.0.0, and the .NET program host | [MIT](licenses/dotnet-MIT.txt), with [their own notices](licenses/dotnet-THIRD-PARTY-NOTICES.txt) | .NET Foundation and Contributors | [dotnet](https://github.com/dotnet/dotnet) |

These are used unchanged. The source of the MPL-2.0 libraries is at the links, at the commit that each package names.

Inside those libraries:

- **PawnIO modules 0.1.6** (signed `.bin` files in LibreHardwareMonitorLib): Copyright (C) namazso,
  [LGPL-2.1](licenses/LGPL-2.1.txt) or later. [Source](https://github.com/namazso/PawnIO.Modules/tree/0.1.6). They are used unchanged.
- **pci.ids** (in DiskInfoToolkit): Copyright Martin Mares and Albert Pool. GPL-2.0 or later, or the 3-clause BSD license;
  used here under the GPL. [The PCI ID Project](https://pci-ids.ucw.cz/).
- **usb.ids** (in DiskInfoToolkit): maintained by Stephen J. Gowdy. GPL-2.0 or later, or the 3-clause BSD license; used here
  under the GPL. [USB ID Repository](http://www.linux-usb.org/usb-ids.html).
- **minizip** (in MonoPosixHelper): Copyright (C) 1998-2010 Gilles Vollant, with changes Copyright (C) 2009-2010 Mathias Svensson.
  **zlib**: Copyright (C) Jean-loup Gailly and Mark Adler.

## Only in the setup program and what it installs

The setup program also brings .NET itself, so that it need not be installed, and is made with Inno Setup.

| Component | License | Copyright | Source |
| --- | --- | --- | --- |
| .NET 10 runtime and Windows Forms, unchanged | MIT, and others: `licenses/Microsoft.NETCore.App-*.txt`, `licenses/Microsoft.WindowsDesktop.App-*.txt` | .NET Foundation and contributors | [dotnet](https://github.com/dotnet/dotnet) |
| Inno Setup 6.7.3, in the setup and uninstall programs | `licenses/InnoSetup.txt` | 1997-2026 Jordan Russell, 2000-2026 Martijn Laan | [issrc](https://github.com/jrsoftware/issrc) |

Those files are added when the setup program is made. Microsoft [says](https://github.com/dotnet/core/blob/main/license-information-windows.md)
that its build of one of the .NET files, `coreclr.dll`, and .NET inside single-file programs such as the sensor helper, are under the
[.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm), not the MIT license. That is a license from Microsoft to
you for those files. They are the platform that this app runs on, not part of its GPL-3.0 source.

**Source code of this version:** <https://github.com/CommonDocsOrg/StreamyDeckyDuck/tree/v0.0.1>, with everything needed to make the same
setup program.

## Not included

- **PawnIO**, the driver that the optional sensor helper needs, is a separate program under GPL-2.0 or later with an exception.
  This project neither contains nor installs it. [Source](https://github.com/namazso/PawnIO).
- **.NET 10**, if you build the app yourself: that copy uses the one on your PC.
- Only used by the tests: xunit, xunit.analyzers and xunit.runner.visualstudio (Apache-2.0); Microsoft.NET.Test.Sdk,
  Microsoft.CodeCoverage, Microsoft.TestPlatform and Newtonsoft.Json (MIT).

## Data

- Weather data by [Open-Meteo.com](https://open-meteo.com/), under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
  The app rounds it and turns weather codes into words and pictures.
- Place names by [GeoNames](https://www.geonames.org/), through Open-Meteo, under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).

## Artwork

The app's own icons are drawn by its code. App and folder icons are read from the PC while it runs, and none are included.
The pictures in `docs` show made-up apps and readings.
