# Triangle meshes for sdf(name)

The app reads `index.json` once at start-up, so a mesh is added or changed without recompiling: copy the STL or PLY file here,
add a line to `index.json`, and reload the page. The mesh files themselves are fetched only when used.

```jsonc
{ "name": "bunny",                  // used in formulas as sdf(bunny): a letter first, then letters, digits and single _;
                                    // unique, case does not matter; not and, or, not, if, in, true, false
  "file": "bunny.stl",              // STL or PLY (binary or ASCII) in this folder, closed and consistently oriented
  "description": "Stanford bunny" } // shown in the list; optional
```

- The order here is the order of the list; the first mesh is the one selected at the start.
- Comments and trailing commas are allowed. Bad entries (also misspelt properties) are left out and reported in the
  Domain panel, section Meshes.
- An example uses a mesh by its name (`"mesh"` in `../examples`), so renaming or removing a mesh here breaks its examples.
- For the published app edit `publish/wwwroot/meshes` in the same way. If there are `index.json.br` and `index.json.gz`
  (made by `dotnet publish`), delete them: they hold the old text.
- The development server (`dotnet run`) answers 404 for a `.ply` file added after the last build: build once. STL files
  and the published app do not need this.
