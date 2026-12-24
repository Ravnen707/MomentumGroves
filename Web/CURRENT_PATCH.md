# MomentumGroves Web 1.8.1

## Release overview

Web 1.8.1 is a bug-fix release that keeps localhost available when a router restart or DHCP renewal changes the PC's private address.

## Bug Fixes

- Fixed Windows socket error 10049 at startup when the saved MobileSync address is no longer assigned. Web uses a single eligible replacement on the same subnet for HTTPS sync or skips sync for that run if no unique match exists.
- Updated startup diagnostics to distinguish an unavailable listener address, a port already in use and HTTPS certificate problems.
