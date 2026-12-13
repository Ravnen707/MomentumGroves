# Android signing migration rehearsal

This is a plan. Obtain approval before starting an emulator, running tests or creating any signing lineage. A lineage signed by the real legacy key can authorize a transition on a real installation. Keep it and any transition APK offline.

## Isolation

Use a disposable environment without physical device access, wireless pairing or production network access. Use a separate ADB server, an explicit emulator serial, a clean AVD, test feed, project copy, build history and signer record. Confirm the emulator property, API level and AVD name before every installation. Stop on ambiguity. Avoid the normal launcher because its device discovery can inspect other devices.

Start with API 35. Repeat on the phone's Android version once supplied by the owner. Cover API 33 and API 32 for the rotation boundary. First use three disposable keys representing the original, production and unrelated identities. A second rehearsal with real signing identities requires separate approval. Keep signing keys on the signing host.

## Acceptance criteria

Keep the application ID unchanged and allocate increasing version codes only in the isolated copy. Inspect each candidate's signature by target API, lineage, version, package and distribution marker. Record the current signer separately from signing history.

| Stage | Required evidence |
|---|---|
| Old Private build N | Start with synthetic data. Record UID, signer, version and data checks. Reboot and snapshot. |
| Negative controls | Higher builds with the new key alone and an unrelated key must be rejected by Android. Confirm the baseline remains intact. |
| Transition N+1 | From the baseline, apply the lineage-bearing update in place using an emulator-only ADB operation. Confirm the new current signer, expected history, unchanged UID and data. A successful install still showing the old signer is not a migration. |
| Post-transition controls | Higher builds signed only by the old key or the unrelated key must fail. Confirm version, signer and data remain unchanged. |
| Private N+2 | Use an ordinary production-only APK through an isolated HTTPS updater with all existing checks. Repeat via ADB from the transition snapshot. |
| Public N+3 | Update in place via ADB. Verify the production signer, absent private endpoint, disabled update checks and unchanged data. |
| Private N+4 | Update in place via ADB. Verify private updates work again and pending changes synchronize exactly once with the test backend. |

For the transition, require installed-data capability. Disable rollback to the old signer. Review and minimize shared UID, permission and authentication grants. Test the default API 33 rotation boundary. API 32 may accept the APK while retaining the legacy signer. API 24–27 cannot use v3 rotation.

After each successful stage cold-start and reboot. Compare local food and training records, offline nutrition data, pending edit identifiers, preferences and provider settings. Read a synthetic Secure Storage value and report only equality. Verify login and token refresh with throwaway accounts on an isolated service. Record unavailable checks as unverified. Distinguish host-side rejection from platform rejection.

Stop on any unexplained change. Preserve sanitized results only. Never change live signer records or counters during a rehearsal. Require a separately verified data recovery plan before considering any physical migration. A signing key backup cannot recover phone data.

See [Android v3](https://source.android.com/docs/security/features/apksigning/v3), [v3.1](https://source.android.com/docs/security/features/apksigning/v3-1) and [apksigner](https://developer.android.com/tools/apksigner).
