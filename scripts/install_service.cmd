@echo off
rem Installs the GhostDPI service (runs during setup, Discord mode by default).
rem The app rewrites the service parameters when the mode or method changes.

sc stop GhostDPI >nul 2>&1
sc delete GhostDPI >nul 2>&1

sc create GhostDPI binPath= "\"%~dp0x86_64\goodbyedpi.exe\" -5 --set-ttl 5 --blacklist \"%~dp0discord-blacklist.txt\" --dns-addr 77.88.8.8 --dns-port 1253 --dnsv6-addr 2a02:6b8::feed:0ff --dnsv6-port 1253" start= demand
sc description GhostDPI "GhostDPI - DPI bypass servisi"
exit /b 0
