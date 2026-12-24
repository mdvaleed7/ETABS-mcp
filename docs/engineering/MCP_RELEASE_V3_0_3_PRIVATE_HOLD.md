# 3.0.3 engineering-context private candidate (HOLD)

Public 3.0.2 is unchanged. This detached candidate advances the server and Setup version from 3.0.2 to 3.0.3; engineering context implementation is the exact preceding d413be570783eddcf52fa77f398e9f012d525493 source, with no intended logic change. One newly exposed read-only observation tool in each product, yielding ETABS 78/26/17 and SAFE 62/22/15 tools in all/review/results. Legacy schemas remain unchanged at witnessed d413be5 build. Exact 3.0.3 build/package/smoke and live witnesses are separate qualification gates, not inherited proof.

## Verification matrix

| Gate | Exact predecessor d413be5 | 3.0.3 version candidate |
|---|---|---|
| Native SAFE22 PID-bound locked context | PASS, 3933 points / 3808 areas / 14 strips; SLS and ULS finished, raw flag 0 NOT_CHECKED; unchanged model file and PID, scoped repeat stable and v1 hash refused | NOT CHECKED until exact new binary independently observed |
| ETABS24 context | Earlier private candidate scoped read-only benchmark | NOT CHECKED until exact new binary and identified disposable existing model available |
| Native model engineering adequacy | NOT CHECKED | NOT CHECKED |
| Build and automated regression | 150 tests, 12 projects | See exact candidate private build report |
| Packaged protocol and schemas | 6 profile compatibility, parse error recovery, disconnected status, rejected write and ping | See exact candidate private build report |
| Embedded payloads, isolated installer lifecycle | PASS, exact SAFE live binary embedded, 6 fixture registrations each; no real profile touches | See exact candidate private build report |
| Reproducibility | Byte-equivalent second build for both servers and installer | NOT CHECKED until separately repeated |
| Dependency advisories | Official NuGet all 12 projects zero advisory results at time of check; not a general security guarantee | Recheck exact 3.0.3 dependency graph |
| Authenticode and rights | Unsigned installer; no top-level software license in repo; no CSI DLL tracked | HOLD until owner chooses applicable license and vendor rights reviewed |
| Actual AI client registrations / wider CSI versions | NOT CHECKED | NOT CHECKED |

No publication, upgrade of user installation, registry changes, solver runs, or engineering design approval. The installer fixture uses only newly generated temporary targets and does not read or modify real client settings.

## Distribution notices

Tomlyn 2.11.6 license and exact .NET 10.0.16 Windows x64 core runtime pack LICENSE.TXT and THIRD-PARTY-NOTICES.TXT are in docs/third-party. Preserve and accompany the two self-contained server EXEs and the combined Setup EXE with these exact notices (e.g. a release ZIP containing executable plus notices). No vendor CSI DLL should be included: user-installed licensed CSI software is required; reference metadata is compile-only where applicable. Optional native WPF/desktop projects are not packaged in this combined installer and require separate notice, vendor compatibility and redistribution review if distributed. No license grant for this project is inferred from publicly readable code. Obtain the owner's actual license choice and verify relevant CSI/third-party terms before publication.

The exact 3.0.3 source and release assets remain private. Existing public v3.0.2 SHA/payloads remain untouched.

### Exact 3.0.3 package check (2026-12-24)
- .NET SDK 10.0.405 solution build 12 projects, 0 errors/warnings; 107 + 43 = 150 passed, 0 failed/skipped.
- Packaged servers report 3.0.3 in initialize. Six all/review/results profiles compared exactly to witnessed prior private 3.0.2-labelled package; every schema identical; parse errors recovered, errors for disconnected context and unauthorized delete, static workflow resources and denial of arbitrary file URI, ping and EOF exit pass.
- Setup verifies 2 embedded binaries and six-target fixture install/upgrade/uninstall for each; exact fixture runtime bytes and preserved settings verified. No real profile settings touched by fixture.
- Official NuGet vulnerability query (all 12 projects, including transitive, existing graph) returned no vulnerable packages given current official NuGet source, exit 0. Not a certification of security; private package unsigned.
- SHA-256 ETABS 65956292B31A82E223E1ADD682D472CA448C6D61F90DD5D4D9386382318C6A1B ; SAFE CF6A8E9E57D1925D86021940B34C9BA725FFF35EA5AF5BD9CC067B84FCF44864 ; Setup 1885D77CB2A65D8151F7CF46E28C3FE10620BCD9805B8C6B54F4009DF4B2F6AA.
- Private distribution ZIP (single Setup, three third-party notices, HOLD note and checksum manifest checked byte for byte from each entry) SHA-256 69DC49A64176A16DD373DF08912197E71353BA87042A0EBFC9E6D1AB4007EA4F.
- The preceding d413be5 exact private installer and both server executable hashes reproduced byte-for-byte. Reproduction of new 3.0.3 exact hashes remains NOT CHECKED.
- Exact new binary native SAFE/ETABS context witnesses remain NOT CHECKED pending independent ownership handoff. The earlier v2 context result is not a native validation of the changed version bytes. No new solver or application launch.
