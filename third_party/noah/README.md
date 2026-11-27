Noah is used as the source reference for US disc formats, menu resources, field geometry/walkmesh/texture formats, sprite
frames/animation timelines, dialogue encoding and field opcode semantics: https://github.com/yaz0r/Noah

Reference checkout: d725fe231e56a895c17df0554042b9e2bd1acb78.
The upstream MIT notice is retained in LICENSE. No original retail assets are
included here, and Noah's renderer is not used by Xeno.

The SPU DSP sources from that same checkout were **BSD-3-Clause**, credited to
pSXAuthor and R. Belmont, rather than MIT. They are no longer kept here: the
offline audio converter that used them moved into wol-engine, which owns the
console's sound driver and SPU. The engine's third-party notices carry that
attribution.
