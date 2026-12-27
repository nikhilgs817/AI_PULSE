# Third-party notices

AI Pulse includes unmodified open-source libraries and a self-contained .NET runtime. Their licenses and copyright notices apply independently of AI Pulse's MIT license. Package license texts are included under [docs/licenses](docs/licenses). Runtime license and third-party notices are also supplied with self-contained builds.

LibreHardwareMonitor, BlackSharp, DiskInfoToolkit and RAMSPDToolkit use MPL-2.0. Their corresponding source is available at the pinned repository links below; no changes were made to those libraries. The source remains under MPL-2.0. SQLite is in the public domain; SQLitePCLRaw wrappers use Apache-2.0. Skia and HarfBuzz native component notices are included with their packages. ANGLE and HidSharp have bundled license files with their full terms.

PawnIO is an optional, separately installed driver, not bundled in these installers. Obtain its official signed installer and source from https://github.com/namazso/PawnIO. Ollama, Codex and Claude are independently installed products, not distributed as part of AI Pulse.

Official OpenTelemetry protocol definitions are included unmodified at a pinned revision under `src/AiPulse/Telemetry/Proto`, licensed under Apache-2.0. Their license is included under `docs/licenses/OpenTelemetry-Proto-LICENSE.txt`; C# wire types are generated during the build. Google.Protobuf uses BSD-3-Clause.

The marks of Claude, OpenAI and Google Gemini in the compact window come from [Simple Icons](https://github.com/simple-icons/simple-icons) (CC0-1.0). They are trademarks of their owners and only name the service.

The following inventory is generated from the resolved dependency lock file. Some entries are build-only or platform-specific and are not present in every installer.

| Package | Version | Declared license | Source |
| --- | --- | --- | --- |
| Avalonia | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.Angle.Windows.Natives | 2.1.27548.20260419 | LICENSE | https://github.com/AvaloniaUI/angle/tree/1c89805903c1482166356d3b950d474973180e61 |
| Avalonia.BuildServices | 11.3.2 | MIT | https://github.com/AvaloniaUI/Avalonia.BuildServices/tree/777f975b0a0cecf0311273711d56697212c558c0 |
| Avalonia.Desktop | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.FreeDesktop | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.FreeDesktop.AtSpi | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.HarfBuzz | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.Native | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.Remote.Protocol | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.Skia | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.Themes.Fluent | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.Win32 | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| Avalonia.X11 | 12.1.4 | MIT | https://github.com/AvaloniaUI/Avalonia/tree/2d79ba55fae1b1e71c69f93a668080c9029e6a31 |
| BlackSharp.Core | 1.0.7 | MPL-2.0 | https://github.com/Blacktempel/BlackSharp/tree/c70b735c6cec123ee8a046ac4a0bc6c606f52cf0 |
| DiskInfoToolkit | 1.1.2 | MPL-2.0 | https://github.com/Blacktempel/DiskInfoToolkit/tree/25319eae5781e75bcf141e844ceab2afe94d40ea |
| Google.Protobuf | 3.36.2 | BSD-3-Clause | https://github.com/protocolbuffers/protobuf/tree/2c74169b34066ceb8ddb6b882fcb3fb32d737a55 |
| Grpc.Tools | 2.85.0 | Apache-2.0 | https://github.com/grpc/grpc/tree/cc92f57677a4b8283821affef0648e8c9a6ff9a8 |
| HarfBuzzSharp | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/2888c737ad016d584c74525e2d35db5097ea8576 |
| HarfBuzzSharp.NativeAssets.Linux | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/2888c737ad016d584c74525e2d35db5097ea8576 |
| HarfBuzzSharp.NativeAssets.WebAssembly | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/2888c737ad016d584c74525e2d35db5097ea8576 |
| HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/2888c737ad016d584c74525e2d35db5097ea8576 |
| HarfBuzzSharp.NativeAssets.macOS | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/2888c737ad016d584c74525e2d35db5097ea8576 |
| HidSharp | 2.6.4 | LICENSE.txt | https://software.seekye.com/hidsharp |
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/3d331e3370efb858411f19511373eff65a218701 |
| MicroCom.Runtime | 0.11.6 | MIT | https://github.com/kekekeks/MicroCom/tree/76785efcafd91b5902fd19dd11145f6dd655b7b4 |
| Microsoft.Data.Sqlite | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| Microsoft.Data.Sqlite.Core | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| Microsoft.Extensions.Hosting.WindowsServices | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| Mono.Posix.NETStandard | 1.0.0 | https://go.microsoft.com/fwlink/?linkid=869050 | https://go.microsoft.com/fwlink/?linkid=869051 |
| RAMSPDToolkit-NDD | 1.4.2 | MPL-2.0 | https://github.com/Blacktempel/RAMSPDToolkit/tree/3b47b960e0830fef344624ad5e389675d5f0a1ce |
| SQLitePCLRaw.bundle_e_sqlite3 | 2.1.13 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.core | 2.1.13 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.lib.e_sqlite3 | 3.53.3 | LICENSE.txt | https://github.com/sourcegear/sqlite-builds/tree/e7d537a1576bac9d7452411c4468640fa730de3e |
| SQLitePCLRaw.provider.e_sqlite3 | 2.1.13 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SkiaSharp | 3.119.4 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5 |
| SkiaSharp.NativeAssets.Linux | 3.119.4 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5 |
| SkiaSharp.NativeAssets.WebAssembly | 3.119.4 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5 |
| SkiaSharp.NativeAssets.Win32 | 3.119.4 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5 |
| SkiaSharp.NativeAssets.macOS | 3.119.4 | MIT | https://go.microsoft.com/fwlink/?linkid=868515/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5 |
| System.CodeDom | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| System.Configuration.ConfigurationManager | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| System.Diagnostics.PerformanceCounter | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| System.IO.FileSystem.AccessControl | 5.0.0 | MIT | git://github.com/dotnet/runtime/tree/cf258a14b70ad9069470a108f13765e0e5988f51 |
| System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| System.Management | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| System.Security.Cryptography.ProtectedData | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| System.ServiceProcess.ServiceController | 10.0.13 | MIT | https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699 |
| Tmds.DBus.Protocol | 0.94.1 | MIT | https://github.com/tmds/Tmds.DBus/tree/b4a7fed0b878f74cb54f7cca84d2889af4e596ba |
| runtime.android-arm.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.android-arm64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.android-x64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.android-x86.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-arm.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-arm64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-bionic-arm64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-bionic-x64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-musl-arm.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-musl-arm64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-musl-x64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.linux-x64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.maccatalyst-arm64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.maccatalyst-x64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.osx-arm64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
| runtime.osx-x64.runtime.native.System.IO.Ports | 10.0.3 | MIT | https://github.com/dotnet/dotnet/tree/c2435c3e0f46de784341ac3ed62863ce77e117b4 |
