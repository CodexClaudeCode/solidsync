# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

(The add-in panel is native WinForms drawn inside SOLIDWORKS; design mockups are made as HTML and then rebuilt in WinForms. The web viewer at /viewer/ is a real web page.)

## Users

Robotics and school teams of 3-10 students working in SOLIDWORKS on shared assemblies of 100-500 parts, usually against competition deadlines. They sit in SOLIDWORKS all session; the SolidSync panel lives in the right-hand task pane next to their model.

## Product Purpose

SolidSync is "Dropbox that understands SOLIDWORKS": cloud sync of a project folder, automatic edit locks, live reload of teammates' saves, version history with restore, drafts, milestones, notes, and end-to-end encryption. Success: nobody overwrites anyone's work, everyone always has the latest parts, and finding the right part in a big assembly is fast.

## Positioning

Onshape-style teamwork for SOLIDWORKS without PDM: it knows assemblies, parts, locks and mates, not just files, and the server never sees the CAD data (encrypted on each PC).

## Operating Context

Used inside SOLIDWORKS 2025 on Windows, in a narrow task pane (about 300-400 px wide, full window height), beside the 3D model and the FeatureManager tree. Most frequent jobs in a session (confirmed by the user): find a part fast in a big tree; see what teammates are doing and what changed; manage their own locks, drafts, publishing and releasing.

## Capabilities and Constraints

Files: assemblies (.SLDASM) shown as folders containing their parts, drawings, other parts, hidden files. Per-file states: editing by me, locked by a teammate, update waiting, draft, notes, open by someone, not synced. Actions: lock, release, ask to release, history/restore, notes, draft/publish, hide, rename, delete for everyone (soft), milestones, team/invite, web viewer. Thumbnails come from Windows' SOLIDWORKS shell previews. Panel UI is owner-drawn WinForms (C# 5, .NET 4.8), so designs must be buildable with GDI+ drawing.

## Brand Commitments

Name: SolidSync. Colours limited to black, white and deep red; no neon (user's binding instruction). The user previously asked for "liquid glass"; after seeing two rounds they called the result too basic and "vibe coded". It must not look like a website (no marketing cards, big rounded boxes), must not be plain/default, and must not be busy with badges and colours across 200+ rows.

## Evidence on Hand

No real users' data or testimonials; mockups use synthetic example assemblies (Drivetrain, Gearbox, etc.) and must be labelled as examples.

## Product Principles

1. The model is the star: the panel supports work in SOLIDWORKS and never competes with it.
2. Scan 200+ rows calmly: state is readable at a glance without a badge on every row.
3. Your own work and your teammates' activity are always one glance away.
4. Nothing is ever lost: every destructive-looking action is reversible and says so.
