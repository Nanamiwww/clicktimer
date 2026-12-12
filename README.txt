ClickTimer 鼠标定时点击器 v1.3.3
================================

直接使用请下载 Windows 便携包，解压后运行 ClickTimer.exe。
操作方法、时间范围和异常处理见同目录的「使用说明.txt」。

构建和测试
  在 Windows 上运行 build.bat，使用 .NET Framework 4.x 的 C# 编译器生成 ClickTimer.exe。
  建议使用 .NET Framework 4.8。无需 NuGet。同名程序已存在时，构建脚本会自动编号。
  在源码根目录用 PowerShell 运行 .\tests\run.ps1 和 .\ui-tests\Run.ps1。
  测试使用模拟输入和隔离设置，不向真实目标发送鼠标点击。
  第二组可通过 -Destination 指定尚不存在的目录，保存离屏渲染和测试文件。

文件说明
  Program.cs           程序入口、单实例、设置保存和迁移
  Profiles.cs          常用方案管理
  MainForm.cs          任务状态、退出确认和停止热键
  MainForm.Layout.cs   主窗布局、缩放、尺寸与边缘操作
  MainForm.Motion.cs   最小化、恢复与关闭过渡
  Theme.cs             控件样式、绘制与交互动画
  Engine.cs            计时、点击、暂停和停止
  Picker.cs            定格选点、放大镜与位置标记
  Native.cs            Windows 输入、窗口核验和 DPI 接口
  app.ico              程序图标
  tests、ui-tests      隔离测试和界面测试

版本记录
  v1.3.3  恢复时先绘制控件再显示窗口。空闲时手动最小化、恢复和关闭增加短过渡。
  v1.3.2  修复切换缩放、收起运行记录后出现多余滚动条的问题，补充操作与展开动画。
  v1.3.1  简化标题栏、边框、坐标和时间输入区，同点模式自动收起第二行。
  v1.3    增加命名方案、位置预览、目标窗口保护、超时取消和可选停止键。
  v1.2    更新界面与拾取流程，补充主键抬起异常的恢复提示，修订计时说明。
  v1.1    点击前确认光标位置，按下后尝试抬起。间隔最短 0.1 秒。

