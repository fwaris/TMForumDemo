# iFS 2027 submission package

This directory contains the double-blind **regular research paper (long)**
prepared for the First International Conference on Foundations and Formal
Methods for Software and Systems (iFS 2027), part of ETAPS 2027.

## Files

- `ifs_2027_submission.tex` — LNCS-formatted manuscript source.
- `ifs_2027_submission.bib` — bibliography database.
- `ifs_2027_submission.pdf` — compiled submission PDF.
- `llncs.cls` and `splncs04.bst` — official Springer LNCS style files.
- `llncsdoc.pdf` and `readme.txt` — official Springer template documentation.

## Submission profile

- Category: regular research paper (long).
- Format: Springer LNCS using `llncs.cls`.
- Limit: 16 pages of main text plus up to 2 pages of references; an optional
  appendix of up to 6 pages may follow the main text.
- Review: double blind for iFS regular research papers. Author names,
  institutions, identifying acknowledgments, and non-anonymous artifact URLs
  must remain absent until the camera-ready version.
- Required statement: the data-availability statement appears immediately
  before the references.
- Submission deadline: October 15, 2026, Anywhere on Earth.

The conference-specific rules are at <https://etaps.org/2027/conferences/ifs/>
and the joint ETAPS call is at <https://etaps.org/2027/cfp/>.

## Build

From the repository root:

```sh
.codex/skills/tex-pdf-build/scripts/build_tex_pdf.sh \
  docs/ifs_2027/ifs_2027_submission.tex
```

Before submission, confirm the main-text and reference page counts separately,
inspect the PDF metadata for identifying information, and provide an anonymized
artifact link. For the camera-ready version, restore author/institute metadata
and replace the provisional data-availability wording with the public archive.
