# Third-party notices: Studio500 (Bartlow Enterprises)

Studio500 source code is owned by Bartlow Enterprises Ltd. and is published with all rights reserved (no license file is included yet). The libraries below are used unmodified through NuGet and keep their own licenses. Ship this file and the license texts with every build or copy of Studio 500 that is given to anyone.

Versions are pinned in the .csproj files. Licenses were read from each package's .nuspec and license file in the NuGet cache on 2026-11-22.

## Direct dependencies

| Package | Version | License | Source |
|---|---|---|---|
| OPCFoundation.NetStandard.Opc.Ua.Server | 2.0.2 | OPC Foundation MIT License 1.00 | https://github.com/OPCFoundation/UA-.NETStandard |
| OPCFoundation.NetStandard.Opc.Ua.Client | 2.0.2 | OPC Foundation MIT License 1.00 | same |
| OPCFoundation.NetStandard.Opc.Ua.Configuration | 2.0.2 | OPC Foundation MIT License 1.00 | same |
| libplctag (libplctag.NET wrapper) | 1.5.2 | MPL-2.0 | https://github.com/libplctag/libplctag.NET |
| libplctag.NativeImport (native libplctag core 2.7.2) | 1.1.0 | MPL-2.0 (core is dual MPL-2.0 or LGPL-2+; Bartlow uses it under MPL-2.0) | https://github.com/libplctag/libplctag |
| Microsoft.Extensions.Hosting, .Hosting.WindowsServices, .Hosting.Systemd, .Logging.Abstractions | 10.0.13 | MIT | https://github.com/dotnet/runtime |
| .NET 10 runtime (in self-contained publish output) | 10.0.x | MIT | https://github.com/dotnet/runtime |
| Windows Forms (Studio500.Config only, part of the Windows Desktop runtime) | 10.0.x | MIT | https://github.com/dotnet/winforms |

## Transitive dependencies (pulled in by the packages above)

| Package | Version | License |
|---|---|---|
| OPCFoundation.NetStandard.Opc.Ua.Core, .Core.Types, .Core.Schema, .Types, .Security.Certificates | 2.0.2 | OPC Foundation MIT License 1.00 |
| BitFaster.Caching | 2.6.1 | MIT (Copyright (c) 2020 Alex Peck) |
| Polly.Core, Polly.Extensions, Polly.RateLimiting | 8.4.2 | BSD-3-Clause |
| Microsoft.Extensions.* (Configuration, DependencyInjection, Diagnostics, Http, Logging, Options, Primitives, FileProviders, Telemetry, Resilience, Compliance, AmbientMetadata, ObjectPool) | 10.0.13 / 10.11.0 | MIT |
| Microsoft.Bcl.TimeProvider, System.Threading.RateLimiting, System.Diagnostics.EventLog, System.ServiceProcess.ServiceController | 10.0.13 | MIT |

No GPL-only package is used.

## What the licenses require (engineering reading, not legal advice)

- **MIT and BSD-3-Clause:** keep the copyright and license notice with any copy given to someone else. Our code stays ours.
- **MPL-2.0 (libplctag):** file-level copyleft. We use libplctag unmodified, so our own files stay proprietary. If we ever modify a libplctag source file and distribute it, that file's source must be offered under MPL-2.0. Ship a notice and a link to the libplctag source with any distributed build.
- **OPC Foundation MIT License 1.00:** permissive. Versions before 1.5.378.65 carried RCL/GPLv2 terms; 2.0.2 is MIT. Full text: https://opcfoundation.org/license/mit.html. The NuGet packages set requireLicenseAcceptance; restoring them from the command line accepts that MIT license.

## License texts

- OPC Foundation MIT License 1.00: https://opcfoundation.org/license/mit.html (also LICENSE.txt inside each OPCFoundation package)
- Mozilla Public License 2.0: https://www.mozilla.org/en-US/MPL/2.0/ (libplctag LICENSE-1.MPL)
- MIT (.NET): https://github.com/dotnet/runtime/blob/main/LICENSE.TXT
- MIT (BitFaster.Caching): https://github.com/bitfaster/BitFaster.Caching/blob/main/LICENSE
- BSD-3-Clause (Polly): https://github.com/App-vNext/Polly/blob/main/LICENSE

## Avalonia UI (Studio500.Desktop, added 2026-11-23)

Studio500.Desktop is the cross-platform editor. These packages were restored from nuget.org, versions read from the NuGet cache on 2026-11-23. Licenses are MIT unless noted.

Direct:

| Package | Version | License | Source |
|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter | 12.1.6 | MIT | https://github.com/AvaloniaUI/Avalonia |

Transitive (from the Avalonia 12.1.6 graph):

| Package | Version | License |
|---|---|---|
| Avalonia.BuildServices | 11.3.2 | MIT |
| Avalonia.FreeDesktop, Avalonia.FreeDesktop.AtSpi, Avalonia.HarfBuzz, Avalonia.Native, Avalonia.Remote.Protocol, Avalonia.Skia, Avalonia.Win32, Avalonia.X11 | 12.1.6 | MIT |
| MicroCom.Runtime | 0.11.6 | MIT |
| HarfBuzzSharp and HarfBuzzSharp.NativeAssets.* | 8.3.1.3 | MIT |
| SkiaSharp and SkiaSharp.NativeAssets.* | 3.119.4 | MIT |
| Avalonia.Angle.Windows.Natives (Windows only) | 2.1.27548.20260419 | BSD-style / ANGLE license text in the package |

Still no GPL-only package.
