<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/tcpTrigger-logo-dark.svg">
  <img src="assets/tcpTrigger-logo.svg" alt="tcpTrigger" width="128">
</picture>

tcpTrigger
==========

tcpTrigger is a Windows service intended to notify you of incoming network connections. You specify what to monitor, and the actions to take when a connection is detected. Actions include: writing to a log, sending a notification email, and launching an external script or application.

##### Settings
![Settings](assets/settings.gif "Settings Manager")


Download
--------
**[Click here to download latest .msi installer](https://github.com/R-Smith/tcpTrigger/releases/latest/download/tcpTrigger.Setup.msi)**
##### (1.3.5 released on August 7, 2023)

##### Notes
* .NET 4.5 or greater is required.
* My build environment is Microsoft Visual Studio Community 2022 and WiX Toolset v4.0.1.



Features
--------
New release. Feature list, documentation, and deployment guide coming soon. The application includes built-in documentation.



Screenshots
--------------------
##### Name poison detection example (popup alert)
![tcpTrigger name poison detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.NamePoison.png?raw=true "tcpTrigger name poison detection")

##### Rogue DHCP server detection example (email alert)
![tcpTrigger rogue DHCP server detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.RogueDHCP.png?raw=true "tcpTrigger rogue DHCP server detection")

##### Port scan detection example (email alert)
![tcpTrigger half-open scan detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.PortScan.png?raw=true "tcpTrigger half-open scan detection")

##### Ping detection example (popup alert)
![tcpTrigger ping detection](https://github.com/R-Smith/supporting-docs/raw/master/tcpTrigger/tcpTrigger.Ping.png?raw=true "tcpTrigger ping detection")
