# Screenshots

The pictures in the README and the guide come from CI: the UI tests start a test copy with sample data and save
every page in light and dark (the `page-screenshots` artifact of a CI run). The admin banner CI adds is cropped
off.

## Benchmarks and Hardware: taken on a real PC

CI has no speed history and no AMD GPU, so these two pages come out empty there. To add real ones:

1. On the Strix Halo PC, open Gufo Manager at its usual size (about 1280x800 or larger) in light mode.
2. **Benchmarks**: open the text server's page, Benchmarks tab, with a few speed runs and one quality check in
   the table. **Hardware**: the Hardware page while the text server runs.
3. Press **Win+Shift+S**, choose **Window**, and click Gufo Manager. Save each as PNG: `benchmarks.png` and
   `hardware.png`.
4. Before sharing, check each picture shows **no personal paths** (a `C:\Users\...` folder), **no user name**
   and **no other window**. A model's file name is fine; a GGUF path under your user folder isn't. Nicknames
   are fine.
5. Put them in this folder in a pull request (or hand them to whoever maintains the docs). They're checked
   again before they're added to the guide's Benchmarks and Hardware sections.
