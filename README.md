# 蓝牙电量

在 Windows 任务栏常驻显示蓝牙设备的电量，不用每次点开蓝牙设置。

![各类设备的图标](docs/icons.png)

## 使用

1. 在 [Releases](../../releases) 下载 `BluetoothBattery.zip`，解压。
2. 把「蓝牙电量.exe」放到一个不会删的位置，双击打开。之后开机会自动启动。
3. 程序没有数字签名，Windows 可能提示「已保护你的电脑」，点「更多信息 → 仍要运行」。

没看到图标的话，点一下右下角的「^」，把它拖到任务栏上。卸载：右键图标 →「卸载」，再删掉 exe。

## 功能

- 自动识别已连接的蓝牙耳机、鼠标、键盘、手柄和音箱，各有对应图标
- 部分 vivo 耳机可以分别显示左右耳电量
- 20% 及以下变红并提醒一次
- 右键菜单可以隐藏设备、更换图标、让耳机自动连接电脑（默认关闭）
- 不联网

## 限制

- 只能显示 Windows 读得到电量的蓝牙设备；用 2.4G 接收器的设备基本不支持
- 目前只在一台 Windows 11 电脑上测试过，实际读数验证过的设备只有 vivo TWS Air2 和 VK M3 lite
- 手柄、键盘、音箱和 Windows 10 尚未实测

## 编译

不需要安装开发工具，用系统自带的 .NET Framework 编译器：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

## 致谢

vivo 耳机的电量协议资料来自 [Zhaoyi-ya/TWS-Pods-PC](https://github.com/Zhaoyi-ya/TWS-Pods-PC)。