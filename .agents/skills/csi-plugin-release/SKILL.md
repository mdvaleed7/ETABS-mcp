---
name: csi-plugin-release
description: Verify and package an already-built ETABS or SAFE C# plugin for local review and distribution.
---

# CSI plugin release

Use a clean Release build for the correct product and CSI major version. Require .NET 8 Windows, x64, native `cPluginContract`, successful `Main` and `Info`, verified dependencies and no missing vendor assemblies.

Run `qa/host-lab/Package.ps1` with a new empty output directory and saved build response. Check all three runtime files and SHA256SUMS. Never distribute `ETABSv1.dll`, `SAFEv1.dll`, user models, registration state, credentials or local installation settings.

Verify package hashes and test in a disposable CSI model. Keep compilation checks separate from two observed native close and reopen cycles. Remove only temporary registrations.
