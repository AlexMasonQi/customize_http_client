# Forge API HTTP Client

Forge API HTTP Client 是一个基于 WinUI 3 的桌面 HTTP 调试客户端，用于离线管理 API 请求、环境变量和响应结果。项目当前面向 Windows 桌面端，支持直接调试运行，也支持通过 MSIX 侧载安装包分发。

## 功能概览

- Collection Tree：支持文件夹、HTTP 请求、MCP Server 请求的新增、重命名、复制、粘贴、删除、搜索和右键菜单。
- HTTP 请求编辑：支持 Method、URL、Auth、Headers、Body、Params 编辑。
- 环境变量：支持 `{{variable_name}}` 形式引用、输入提示、悬浮查看变量值、普通/密钥变量管理。
- Auth 联动：Bearer Token、API Key 等认证配置会同步到请求头；选择 None 时不会自动代入认证头。
- 请求发送：基于 `HttpClient` 发送请求，支持自定义 Header、Query Params、Request Body 和响应耗时统计。
- 响应查看：支持 Body、Headers、Cookies、Test Results、Console 多视图。
- JSON 展示：请求体和响应体支持代码编辑器风格的深色背景、自动换行和 JSON 高亮展示。
- 主题与视觉：支持跟随系统、浅色、深色模式；在支持的系统上启用 Desktop Acrylic Thin，旧系统会自动切换到兼容背景。
- 离线保存：请求记录、环境变量和设置均保存到本地文件，不依赖云端。
- 调试日志：请求地址、请求体、请求头、响应头和响应体会写入本地日志，便于排查和对比 Postman 行为。
- MSIX 打包：包含 WinUI/.NET 自包含配置，并提供侧载安装包所需的依赖和测试证书。

## 运行环境

- Windows 10 1809 或更高版本，建议 Windows 10 19045+ / Windows 11。
- Visual Studio 2022，安装 `.NET desktop development` 和 `Windows application development` 相关组件。
- .NET 8 SDK。
- Windows App SDK，当前项目引用 `Microsoft.WindowsAppSDK 2.1.3`。

> Windows 10 上 `DesktopAcrylicController` 可能因为系统版本、透明效果设置、远程桌面或显卡策略而不可用。项目会检测支持情况，并在不可用时使用兼容背景。若希望尽量看到真实 Acrylic 效果，请开启 Windows 设置中的“透明效果”。

## 项目结构

```text
.
├─ customize_http_client/
│  ├─ MainWindow.xaml              # 主界面布局和样式
│  ├─ MainWindow.xaml.cs           # 主要交互、请求、存储、主题逻辑
│  ├─ Assets/                      # App 图标和视觉资源
│  └─ customize_http_client.csproj # WinUI 3 应用项目
├─ customize_http_client (Package)/
│  ├─ Package.appxmanifest         # MSIX manifest
│  ├─ Images/                      # MSIX 安装包图标资源
│  └─ customize_http_client (Package).wapproj
└─ README.md
```

## 本地运行

### Visual Studio

1. 打开 `customize_http_client.slnx`。
2. 调试运行时可选择 `customize_http_client` 项目。
3. 打包或侧载测试时选择 `customize_http_client (Package)` 项目。

### 命令行构建

如果本机 NuGet 缓存已经完整，可以使用：

```powershell
$env:NUGET_PACKAGES='C:\Users\xushi\.nuget\packages'
dotnet build .\customize_http_client\customize_http_client.csproj `
  -c Debug `
  --no-restore `
  -p:Platform=x64 `
  -p:WindowsPackageType=None `
  -p:SelfContained=false `
  -p:WindowsAppSDKSelfContained=false `
  -p:UseAppHost=false
```

运行测试/构建验证：

```powershell
dotnet test .\customize_http_client\customize_http_client.csproj `
  -c Debug `
  --no-restore `
  -p:Platform=x64 `
  -p:WindowsPackageType=None `
  -p:SelfContained=false `
  -p:WindowsAppSDKSelfContained=false `
  -p:UseAppHost=false
```

## MSIX 打包

Release 构建使用自包含模式，便于在另一台电脑上安装：

```powershell
$env:NUGET_PACKAGES='C:\Users\xushi\.nuget\packages'
& 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\amd64\MSBuild.exe' `
  '.\customize_http_client (Package)\customize_http_client (Package).wapproj' `
  /restore `
  /p:Configuration=Release `
  /p:Platform=x64 `
  /p:AppxBundle=Never `
  /p:UapAppxPackageBuildMode=SideloadOnly `
  /p:RestoreSources=C:\Users\xushi\.nuget\packages `
  /p:RestoreIgnoreFailedSources=true
```

常见输出目录：

```text
customize_http_client (Package)\AppPackages\
```

测试包目录中通常包含：

- `.msix` 或 `.msixbundle` 安装包
- `Dependencies\` 依赖包
- `Add-AppDevPackage.ps1` / `Install.ps1`
- 测试证书 `.cer`

## 安装与证书

MSIX 必须由受信任的代码签名证书签名。开发阶段可使用自签名测试证书，但目标电脑需要先信任对应证书。

开发测试安装流程：

1. 将生成的测试包目录完整复制到目标电脑。
2. 将 `.cer` 证书安装到“受信任的根证书颁发机构”。
3. 运行 `Install.ps1` 或双击 MSIX/MSIXBundle 安装。

正式分发建议使用代码签名证书，而不是 Web HTTPS 证书。HTTPS 证书通常用于服务器身份验证，不一定具备 MSIX 代码签名所需的用途。

## 离线数据与日志

应用本地设置默认保存在：

```text
%LOCALAPPDATA%\ForgeHttpClient\storage_settings.json
```

默认离线数据目录：

```text
%USERPROFILE%\Documents\ForgeHttpClient
```

请求调试日志：

```text
%LOCALAPPDATA%\ForgeHttpClient\request_log.txt
```

日志中会记录请求 URL、Headers、Body、响应 Headers 和 Response Body。密钥变量会尽量脱敏，但在提交日志或分享问题时仍应先检查是否包含敏感信息。

## Windows 10 兼容说明

- 图标字体使用 `Segoe MDL2 Assets`，避免 Windows 10 上部分 `Segoe Fluent Icons` 字形缺失。
- Acrylic Thin 使用 `DesktopAcrylicController.IsSupported()` 检测；不支持时自动使用兼容背景。
- Response Body 和 Request Body 使用固定深色代码区，避免参与透明度处理导致可读性下降。

## 开发注意事项

- `config/`、`log/` 等本地数据目录不应入库，它们可能包含真实请求、环境变量或调试日志。
- 不要把请求日志、真实环境变量、私钥、正式签名证书或 `.pfx` 密码提交到仓库。
- Header 中的 `Content-Type` 会作为请求内容头处理，避免被错误加入普通请求头。
- 发送请求前会统一解析 URL、Params、Headers、Body 中的环境变量和 `{{request_id}}`。
- 若请求结果和 Postman 不一致，优先查看 `%LOCALAPPDATA%\ForgeHttpClient\request_log.txt` 对比实际发送内容。
