# Experimental models

The Models page's **Experimental** view lists models that are not in Gufo's catalog. They are **not provided,
supported or quality-checked by Gufo**. Gufo Manager tested each one to load with a Gufo version, and says which.

The list is [src/GufoManager.Core/Models/experimental-models.json](../src/GufoManager.Core/Models/experimental-models.json),
built into the app. `ExperimentalModelsTests` checks it.

## Adding a model

Add a model only after testing it with the Gufo version the README says Gufo Manager is tested with.

1. **Find the files.** Use a Hugging Face repository and a full commit revision (40 hex characters), not a
   branch. Prefer the repository and revision Gufo's catalog uses for the same model. Note each file's path, size
   and the SHA-256 Hugging Face publishes (the `lfs.oid` in `https://huggingface.co/api/models/<repo>/tree/<revision>/<folder>`).
2. **Check the tensor types.** Gufo rejects formats its model support doesn't have. For example, Gufo 0.40.0
   rejects the BF16 expert weights of Qwen4 35B-A3B's UD-Q8_K_XL, while its Q8_0 loads.
3. **Download and verify** the files, then run a test server on a spare port with `gufo serve llm --model <first
   file>` and the settings you'll put in the entry. Check that:
   - it loads without errors (note the `load_completed` line: GPU memory and context);
   - its speed-up (MTP, if it has one) works: `speculative=mtp` at load, and accepted drafts in the request lines;
   - its speed compared with the catalog model it's closest to, on the same prompts;
   - a few coding, reasoning and instruction-following prompts, compared with the catalog model. Describe
     the result honestly: a small test can't show a quality difference.
4. **Add the entry:**
   - `id`: lower case, and not an id in Gufo's catalog.
   - `name`, `description`.
   - `kind`: the server kind (`Llm`, `Asr`, ...).
   - `repo`, `revision`.
   - `folder`: created inside the user's GGUF folder.
   - `files`: `path`, `bytes` and `sha256` for each file. For a split model, list the `-00001-of-` file first:
     servers are pointed at it.
   - `context`, `mtp`: the settings the new server gets.
   - `testedWith`: the Gufo version.
   - `tested`: what the test found, in one or two sentences.
   - `notes`: anything else, such as files from the same repository that don't load.
5. Run the tests. Then add a line to the CHANGELOG.

When a new Gufo version comes out, test each entry again with it (see
[gufo-compatibility.md](gufo-compatibility.md)), then update `testedWith`, or remove an entry that no longer
loads.
