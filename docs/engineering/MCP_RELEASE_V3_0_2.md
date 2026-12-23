# 3.0.2 private release candidate

One Windows x64 combined setup for ETABS and SAFE MCP. Existing default tool schemas and safety model remain unchanged. Optional startup profiles all (77 ETABS/61 SAFE), review (25/21) and results (16/14) restrict discovery and direct invocation; they do not grant writes. Three short static resources per product are available on demand. Existing opt-in table summary/field selection/snapshot pagination is retained. Discovery UTF-8 wire bytes ETABS 23277→5411/4123 (77/82% smaller); SAFE 20161→5671/4468 (72/78% smaller). These are serialized payload measurements, not provider tokens or bills. Hosts control context inclusion.

ETABS named drift and story force corrections: confirm locked exact model and units, direct case Finished, typed BaseReact identity before named drift; story force reads only the existing DatabaseTables display cases, takes exact source rows and never changes output selection. If case absent, select it manually in ETABS; missing/unavailable results stay unchecked. Zero combo inventory is proven only from successful typed count/name roster, not failed getter. All previous/native code assertions remain limited: extraction evidence is not a tall-building code compliance certificate.

Actual ETABS24 synthetic three-storey native QA of framework payload SHA32DE195F53587971A577993E881F54F97375E31A24C3E8096D20BE6F4CC7655F (source 5970b09) passed:
- Full/Quarter 6 signed story-force rows each, bottom shear −60/−50/−30 vs −15/−12.5/−7.5 kN; base My −420/−105 kNm.
- Six X drift values match independent typed control; Quarter = Full/4. Not Run explicitly refused. Y not asserted, no design approval.
- Current display and Results.Setup flags remained intact, authoritative zero combination roster, actual compact table 12 rows/10 fields and selected three-field page with VX kN and stable pagination. Original model restored.
- Raw evidence SHA BA49CACC170187E79689AB3D7132526FB8CC8463709F464578B99ED78DD84CC7; review SHA4D7A0A74311DCA5DCBA3CBEE225491E9088B570F64724BD17914EABC4756740C.

This patch recompiles identical engineering/handler source with 3.0.2 version metadata and improved *isolated* setup diagnostic. The new self-contained executable is not the byte-identical framework artifact. A packaged smoke test is not a fresh exact-binary live-host test; native evidence applies to the verified functional source. SAFE changed profiles/resources and stricter inventory logic are protocol/regression-tested; this patch has no new live SAFE check. The separate old native dashboard asset is unchanged, optional, and not installed by setup. No new actual signed-in AI-client qualification. Prior native host tests are scoped to ETABS24 and SAFE22; installed versions claimed compatible still require their own qualification.

Existing --tool-profile and --no-auto-attach options work with manual local stdio configuration. Setup registration preserves recognized existing custom args, environment and timeout/policy; diagnostic exercises install, upgrade and uninstall only in newly generated test folders. It does not use real client files. Raw exe files are optional advanced stdio runtime files, not separate recommended installers.

The private guarded local Dot recipe originally pins the exact published v3.0.1 executable hashes; keep that restriction until a specific 3.0.2 artifact is independently verified and authorized. No automatic update or registration. The default tool schema remains full. No unsupported native engineering capability, model modification, hidden selection writes, or new release/push is implied.

See MCP_CONTEXT_PROFILES.md and MCP_NAMED_RESULTS_QA.md. Release packaging checksums and tested binary metadata will be recorded in the adjacent private assets manifest.
