# MomentumGroves Mobile 1.3

## Release overview

Changes since Mobile 1.2 are limited to release preparation and distribution. Android features and in-app update behavior are unchanged.

## Distribution and reliability

- A production merge can now publish Mobile independently or alongside Web. Each application advances its own version, so a Web release does not consume a Mobile version.
- Shared releases publish Mobile first. Web publication checks that GitHub still lists the expected Mobile release as latest so installed Android apps can continue to find the correct APK.
- Publication checks block duplicate releases of the same commit and prevent automatic retries from reusing a reserved version. Automatic releases also reject merges that fall behind published Mobile history.
