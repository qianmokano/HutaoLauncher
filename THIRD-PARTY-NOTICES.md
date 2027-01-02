# 第三方组件

## genshin-fps-unlock

- 来源：https://github.com/34736384/genshin-fps-unlock
- 用途：`external/genshin-fps-unlock/UnlockerStub` 原样引入；`FpsUnlocker.cs` 移植自其 `IpcService`
- 许可证：MIT

```text
MIT License

Copyright (c) 2021-Present 34736384

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

```

## Zydis / Zycore

- 来源：https://github.com/zyantific/zydis
- 用途：随 UnlockerStub 静态编译
- 许可证：MIT

```text
The MIT License (MIT)

Copyright (c) 2014-2024 Florian Bernd
Copyright (c) 2014-2024 Joel Höner

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

```

## .NET 运行时、.NET Community Toolkit、Windows Community Toolkit

- 来源：https://github.com/dotnet/runtime 、https://github.com/dotnet/efcore （Microsoft.Data.Sqlite）、https://github.com/CommunityToolkit/dotnet 、https://github.com/CommunityToolkit/Windows
- 用途：随程序发布的运行时、SQLite 访问、MVVM 组件和设置卡片控件
- 许可证：MIT
- 其中包含的第三方组件：`licenses/CommunityToolkit.Mvvm-ThirdPartyNotices.txt`；.NET 运行时见 https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## QRCoder

- 来源：https://github.com/Shane32/QRCoder
- 用途：显示登录二维码
- 许可证：MIT

```text
The MIT License (MIT)

Copyright (c) 2013-2025 Raffael Herrmann
Copyright (c) 2024-2025 Shane Krueger

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## SQLitePCLRaw / SQLite

- 来源：https://github.com/ericsink/SQLitePCL.raw 、https://sqlite.org
- 用途：本地数据库
- 许可证：SQLitePCLRaw 为 Apache License 2.0，Copyright 2014-2024 SourceGear, LLC，全文见 `licenses/Apache-2.0.txt`；SQLite 属于公有领域

## 米游社和祈愿记录接口的参考实现

接口地址、参数和签名方式参考了以下项目，均为 MIT 许可证：

- https://github.com/Scighost/Starward （Copyright (c) 2023 Scighost），另外参考了时长和祈愿记录页面的设计，并使用了其中的常驻角色名单和游戏登录信息的注册表位置
- https://github.com/BTMuli/TeyvatGuide （Copyright (C) 2023-present BTMuli）
- https://github.com/bcmdy/mihoyo-bbs-tools-rs （Copyright (c) 2021-2022 Womsxd，Copyright (c) 2026 bcmdy and MihoyoBBSTools RS contributors）

HoYoLAB 接口参考了 https://github.com/Scighost/Starward 和 https://github.com/seriaati/genshin.py （均为 MIT）。战绩接口和数据格式参考了 Scighost/Starward 和 BTMuli/TeyvatGuide，角色和养成计算器的接口和数据格式参考了 BTMuli/TeyvatGuide 和 seriaati/genshin.py，旅行札记的接口和数据格式参考了 Scighost/Starward 和 seriaati/genshin.py。

人机验证的接口参考了 https://github.com/BTMuli/TeyvatGuide 、https://github.com/seriaati/genshin.py 、https://github.com/nikolai1997/paimon-toolbox 和 https://github.com/MoMo-chan-987/MiyoQian （均为 MIT）。验证组件由极验提供，使用时从 geetest.com 加载，不随程序分发。

## genshin-db

- 来源：https://github.com/theBowja/genshin-db
- 用途：`src/HutaoLauncher.Core/Achievements/achievements.json` 由其中的成就数据转换而成。成就的名称和说明版权归米哈游所有
- 许可证：MIT

```text
MIT License

Copyright (c) 2020 theBowja

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 角色和武器头像

头像由米哈游官方接口提供，版权归米哈游所有，不随程序分发，只在使用时下载到本机。

## Windows App SDK

- 来源：https://github.com/microsoft/windowsappsdk
- 用途：WinUI 3 界面，随程序发布
- 许可证：Microsoft 软件许可条款，全文见发布目录中的 `licenses/WindowsAppSDK-license.txt`，其第三方声明见 `licenses/WindowsAppSDK-NOTICE.txt`

## Win2D

- 来源：https://github.com/microsoft/Win2D （NuGet 包 Microsoft.Graphics.Win2D）
- 用途：绘制动态背景，随程序发布
- 许可证：Microsoft 软件许可条款，全文见 http://www.microsoft.com/web/webpi/eula/eula_win2d_10012014.htm

## Microsoft Edge WebView2 SDK

- 来源：https://www.nuget.org/packages/Microsoft.Web.WebView2
- 用途：Windows App SDK 的依赖
- 许可证：BSD 3-Clause

```text
Copyright (C) Microsoft Corporation. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * The name of Microsoft Corporation, or the names of its contributors 
may not be used to endorse or promote products derived from this
software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Inno Setup

- 来源：https://jrsoftware.org/isinfo.php
- 用途：制作安装程序；`installer/ChineseSimplified.isl` 取自其 6.7.1 版仓库收录的社区翻译（维护者 Zhenghan Yang）
- 许可证：Inno Setup License，Copyright (C) 1997-2026 Jordan Russell，Portions Copyright (C) 2000-2026 Martijn Laan，全文见 https://jrsoftware.org/files/is/license.txt
