<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/tcpTrigger-logo-dark.svg">
  <img src="assets/tcpTrigger-logo.svg" alt="tcpTrigger" width="128">
</picture>

tcpTrigger
==========

Detect intruders on your internal network. A lightweight Windows decoy that alerts you to probes, scans, and lateral movement.

Install tcpTrigger on a Windows system that has no other purpose. Nothing legitimate should ever connect to it, so when something does, it stands out. tcpTrigger only listens: it opens no ports and answers nothing. It logs each connection attempt and alerts you.


A new release is coming soon
----------------------------
The next version of tcpTrigger is in the works, with a redesigned app. Here's a preview.

##### Main window
![tcpTrigger main window](assets/main-window.png "Main window")

##### Settings: Detect tab
![tcpTrigger settings, Detect tab](assets/detect-tab.png "Settings: Detect tab")


Download
--------
**[Click here to download latest .msi installer](https://github.com/R-Smith/tcpTrigger/releases/latest/download/tcpTrigger.Setup.msi)**
##### (1.3.5 released on August 7, 2023)

##### Notes
* .NET 4.5 or greater is required.


Building
--------
To build tcpTrigger from source, see [BUILDING.md](BUILDING.md).


Version 1.3.5
-------------
These screenshots are from version 1.3.5, the current release. The upcoming release looks and works differently.

##### Settings
![Settings](assets/settings.gif "Settings Manager")

##### Name poison detection example (popup alert)
![tcpTrigger name poison detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.NamePoison.png?raw=true "tcpTrigger name poison detection")

##### Rogue DHCP server detection example (email alert)
![tcpTrigger rogue DHCP server detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.RogueDHCP.png?raw=true "tcpTrigger rogue DHCP server detection")

##### Port scan detection example (email alert)
![tcpTrigger half-open scan detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.PortScan.png?raw=true "tcpTrigger half-open scan detection")

##### Ping detection example (popup alert)
![tcpTrigger ping detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.Ping.png?raw=true "tcpTrigger ping detection")
