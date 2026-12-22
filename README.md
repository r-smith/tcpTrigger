<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/tcpTrigger-logo-dark.svg">
  <img src="assets/tcpTrigger-logo.svg" alt="tcpTrigger logo" width="112">
</picture>

# tcpTrigger

**Detect intruders on your internal network.**<br>
A lightweight Windows decoy that alerts you to probes, scans, and lateral movement.

**[Download](#download)** | [Documentation](https://tcptrigger.com/docs/) | [Features](#features) | [Screenshots](#screenshots) | [Release notes](https://github.com/r-smith/tcpTrigger/releases/latest)

![tcpTrigger main window, showing connections and pings from other computers](assets/main-window.png "Main window")

</div>

## How it works

Install tcpTrigger on a Windows system that has no other purpose. Nothing legitimate should ever connect to it, so when something does, it stands out. tcpTrigger only listens: it opens no ports and answers nothing. It logs each connection attempt and alerts you.

## Features

- **Detect** TCP connections, port scans, and pings, over IPv4 and IPv6. UDP and name poisoning detection are optional.
- **Get notified** by email (SMTP or Microsoft 365), webhook (Microsoft Teams, Slack, Discord, and others), or syslog. You can also write to a log file or run a command.
- **Ignore** the traffic you expect, with flexible rules that match by IP address, port, and protocol.
- **Monitor** detections as they happen, in an app that can stay in the system tray.

## Download

**[Download the latest .msi installer](https://github.com/r-smith/tcpTrigger/releases/download/v1.5.0/tcpTrigger-1.5.0-x64.msi)**

Requires 64-bit Windows and .NET Framework 4.8 or later.

> [!NOTE]
> **Upgrading from 1.3.5?** Install the new version over the old one. Your settings carry over. Open Settings and save once to finish the upgrade. See the [release notes](https://github.com/r-smith/tcpTrigger/releases/tag/v1.5.0) for what else has changed.

## Screenshots

### Choose what to detect
![Settings, Detect tab](assets/detect-tab.png "Settings: Detect tab")

### Choose how you're notified
![Settings, Notify tab](assets/notify-tab.png "Settings: Notify tab")

### Ignore the traffic you expect
![Ignore rule editor](assets/ignore-rule.png "Editing an ignore rule")

## Building

To build tcpTrigger from source, see [BUILDING.md](BUILDING.md).
