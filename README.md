<h1 align="center">ClickTimer</h1>

<p align="center">Windows 鼠标定时点击器。定时点击同一处或两个不同位置，完成后移开鼠标或停在原位。</p>

<p align="center">
  <a href="https://github.com/Nanamiwww/clicktimer/releases/download/v1.3.3/ClickTimer-v1.3.3-Windows.zip"><img src="docs/download.svg" width="248" alt="下载 Windows 便携版 v1.3.3"></a>
</p>

<p align="center">
  <a href="使用说明.txt">使用说明</a>　·　<a href="https://github.com/Nanamiwww/clicktimer/releases/tag/v1.3.3">版本更新</a>　·　<a href="https://github.com/Nanamiwww/clicktimer/releases/download/v1.3.3/SHA256SUMS.txt">SHA-256 校验</a>
</p>

<p align="center">
  <img src="docs/preview.png" width="768" alt="ClickTimer v1.3.3 主窗口。首次延迟 5 秒，间隔 10 秒，在两个位置分别点击一次。">
</p>

<p align="center"><sub>图中示例从开始计时算起，第 5 秒点击第一个位置，第 15 秒点击第二个位置，然后移开鼠标。</sub></p>

## 第一次使用

[下载便携包](https://github.com/Nanamiwww/clicktimer/releases/download/v1.3.3/ClickTimer-v1.3.3-Windows.zip)，解压后打开 `ClickTimer.exe`。建议使用 Windows 10 或 11 和 .NET Framework 4.8。打开程序后不会自动点击。

1. **选位置**　点击「拾取」，画面定格后点选目标。用方向键微调，按 <kbd>Enter</kbd> 确认。需要分开选点时，取消勾选「两次点击同一位置」。
2. **设时间**　点击大号数字，输入首次延迟和两次点击间隔。间隔从第一次按下算起，最短 0.1 秒。
3. **核对并开始**　选择移开位置，或在「…」中启用「完成后保持原位」。点「全部预览」核对位置，再点「开始执行」。需要确认目标时，确认完成后才开始计时。

**中途停止**　按 <kbd>F9</kbd> 或点「停止」，取消尚未执行的点击。若停止键被占用，任务不会启动。点击右下角的快捷键，可在 F6 至 F9 中另选一个。

## 常用操作

| 想做什么 | 操作 |
| --- | --- |
| 保存一组坐标和时间，下次直接用 | <kbd>Ctrl</kbd> + <kbd>P</kbd> 打开方案管理 |
| 在屏幕上核对所有位置 | <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>P</kbd> |
| 调整目标窗口保护和超时容限 | <kbd>Alt</kbd> + <kbd>M</kbd> 打开更多设置 |
| 查看实际点击时间、间隔和停止原因 | 展开左下角的「运行记录」 |

<details>
<summary><strong>计时、目标保护与异常恢复</strong></summary>

- 时间可以输入到毫秒。实际执行时间受系统调度和负载影响，默认允许迟到 500 毫秒。超出容限会取消后续点击。
- 目标窗口保护默认开启。窗口移动、最小化或被遮挡时，程序会尝试中止。它无法识别同一窗口内页面或按钮的变化，运行期间请勿移动鼠标。
- 倒计时中关闭窗口会先暂停。取消退出后，需手动点「继续」。已经按下的点击无法撤销。
- 如果界面提示主键可能未松开，请保持鼠标不动，按已注册的停止键，或在主窗口按 <kbd>Ctrl</kbd> + <kbd>Enter</kbd> 尝试原地松开。这可能完成本次点击。
- 「已发出」表示系统接受了输入。操作是否生效，请在目标程序中核对。

</details>

<details>
<summary><strong>升级、配置与下载校验</strong></summary>

退出旧版后再打开新版。首次启动可读取旧版的 `settings.ini`，旧文件保持不变。设置和方案保存在 `%APPDATA%\ClickTimer\settings-v1.3.ini`。方案只保存任务参数，运行记录随退出清空。

便携包内含程序和使用说明，程序未签名。可用以下命令计算文件哈希，再和 [SHA256SUMS.txt](https://github.com/Nanamiwww/clicktimer/releases/download/v1.3.3/SHA256SUMS.txt) 对照。

```powershell
Get-FileHash .\ClickTimer-v1.3.3-Windows.zip -Algorithm SHA256
```

</details>

<details>
<summary><strong>从源码构建与测试</strong></summary>

[下载 v1.3.3 源码](https://github.com/Nanamiwww/clicktimer/releases/download/v1.3.3/ClickTimer-v1.3.3-source.zip)，在源码根目录运行以下命令。构建使用 .NET Framework 自带的 C# 编译器，无需 NuGet。

```powershell
.\build.bat
.\tests\run.ps1
.\ui-tests\Run.ps1
```

构建生成 `ClickTimer.exe`，同名文件已存在时会自动编号。两组测试使用模拟输入，覆盖设置、坐标拾取、计时、停止、界面布局和窗口动画。详见[源码说明及版本记录](README.txt)。

仓库未附开源许可证。

</details>

