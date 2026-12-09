# 课程任务

把课堂派和学习通的待办汇总到一处：按截止时间分组，支持搜索、按平台和类型筛选，勾选即可标记完成。

<p align="center">
  <img src="docs/screenshots/panel-liquid-glass.png" width="300" alt="课程任务面板的液态玻璃外观">
</p>

## 预览

| 莫奈实色外观 | Android 端 |
| :---: | :---: |
| <img src="docs/screenshots/panel.png" width="290" alt="课程任务面板的莫奈实色外观"> | <img src="docs/screenshots/android.jpg" width="330" alt="Android 端的课程任务列表"> |

| 桌面小组件 | 同步进度 |
| :---: | :---: |
| <img src="docs/screenshots/desktop-widget.jpg" width="330" alt="浮在壁纸上的课程待办小组件"> | <img src="docs/screenshots/sync-and-widget.png" width="330" alt="正在同步时的面板与小组件"> |

面板的两种外观都按桌面壁纸取色，并跟随 Windows 的浅色或深色模式；开启「跟随 Wallpaper Engine 取色」后改用当前壁纸的主色。

## 下载与安装

**Android 1.2**：使用原生安卓界面，提供 2×2 桌面小组件。安装 `release/` 中的 APK 即可。

**Windows**：提供 Edge 登录、后台同步、液态玻璃外观、Wallpaper Engine 取色及桌面小组件。完整解压 `release/course-tasks-windows.zip` 后打开「课程任务面板.exe」。需要 Windows 10/11、Microsoft Edge 和 Node.js 22 或以上。

首次使用时点「Edge 登录」，在打开的 Edge 里完成课堂派、学习通的登录；遇到扫码或学校认证也在这里完成。之后打开任务、刷新列表都沿用这份会话。

## 源码结构

```
android/            安卓端源码（原生界面 + 桌面小组件）
windows/            Windows 端源码
  desktop/          原生窗体、小组件、取色与系统集成
  src/              Edge 会话、任务采集与各平台适配
release/            发布附件：APK 与 Windows 压缩包
```

`Build-Android.ps1` 用 JDK 与 Android build-tools 直接编译、签名出 APK；`windows/desktop/Build.ps1` 编译桌面程序。

## 本机数据

缓存、完成状态、Edge 专用资料和登录会话都保存在 `%LOCALAPPDATA%\CourseTaskPanel`，会话文件用当前 Windows 用户的加密保护。仓库的 `.gitignore` 已排除这些文件，请勿把它们提交到版本库。

## 许可证

[MIT](LICENSE)
