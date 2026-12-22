# AFOCS
登录账号：admin
密码：123456
## 构建与打包

- 双击 `Build-Debug.cmd` 编译 x64 Debug 版本。
- 双击 `Build-Release.cmd` 编译 x64 Release 版本。
- 双击 `Build-And-Package.cmd` 编译 Release 版本；编译成功后会调用 `_RunNSIS.cmd` 生成安装程序。

构建定义位于 `build.xml`，依赖已安装 .NET 10 SDK；完整构建还需要本项目所需的 Visual Studio C++ 工具链。打包需要在默认目录 `C:\Program Files (x86)\NSIS` 安装 NSIS。