Retail evidence for runtime/field/FieldOpcodeTable.cs (run from this directory with the project venv):
  probe_lengths.py  runs every handler of the field overlay (tables 800ae2a0 / 800ae6a0) in the MIPS sandbox over
                    eight operand fills and records the PC advance -> probe_lengths.json
  compare.py, merge.py, propose.py  combine the sandbox runs with a static read of each handler (addiu N; sh +0xcc)
                    -> merged.json, proposal.json
  overrides.json    handlers read by hand (notes cite addresses): flow kinds, branch targets, mode-dependent lengths
  gen_table.py      writes ../../../runtime/field/FieldOpcodeTable.cs
  fdis.py, pcw.py   disassembly helpers (pcw.py <code>: PC writes of a handler; fe xx = 1xx)
../retail_field_cases.py writes the sandbox cases the runtime's own opcodes are compared against (FieldVmTests cases).
