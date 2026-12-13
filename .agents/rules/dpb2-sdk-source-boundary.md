---
trigger: model_decision
description: Official DPB2 SDK source boundary and untrusted archive handling for PoE2 extension development and verification
---

# Official DPB2 SDK & Source Boundary

1. **Strict Official SDK Target**: Build and test exclusively against `DPB2_Live` (`0.4.5.107`) and `extracted/DPB2_0.4.5.104` (`extracted/DPB2_0.4.5.106` when present). Never reference `0.4.5.94`, `DreamPoeBot_Slayed`, `DPB2_source.zip`, or any cracked/decompiled DPB2 archives or DRM/authentication bypasses.
2. **Read-Only Archive Inspection**: Never execute `.exe` or `.dll` files from untrusted third-party downloads; inspect archives read-only via stream/hash tools only.
3. **Pre-Test Boundary Check**: Run `scripts/Test-R1Boundary.ps1` (or `scripts/Verify-Dpb2Stack.ps1`) after modifying `.csproj`, `.props`, or build scripts to confirm zero boundary violations.
