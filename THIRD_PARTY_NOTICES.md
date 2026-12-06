# Third-Party Notices & Acknowledgements

This package is licensed under the MIT License (see `LICENSE`). It contains independent implementations and design inspirations acknowledged below, and relies on external Unity packages installed separately by the user.

## Design Reference (MIT)

### Unity-SerializeReferenceExtensions

The polymorphic managed-reference serialization utilities and type selector drawer under `Runtime/Serialization` and `Editor/Serialization` were independently rewritten for this package with API and structure inspired by **Unity-SerializeReferenceExtensions** by Hiroya Aramaki (<https://github.com/mackysoft/Unity-SerializeReferenceExtensions>).

Its original MIT License notice is reproduced below:

```text
MIT License

Copyright (c) 2021 Hiroya Aramaki

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Design Acknowledgement

### Gameplay Tag System (`Runtime/Tags`, `Editor/Tags`)

The hierarchical gameplay tag API design was inspired by **TagTree** by DeiveEx (Unity Asset Store). This package provides an independent implementation and does not include any source code or assets from TagTree.

## External Dependencies (Not Bundled)

This repository does **not** redistribute any Unity Asset Store packages or third-party assets. Users must install required dependencies separately under their respective licenses:

- **Animancer (v8)** by Kybernetik — Unity Asset Store EULA (<https://kybernetik.com.au/animancer/>). Required for `Runtime/Actor/ActorAnimation.cs`.
- **Unity Cinemachine** (`com.unity.cinemachine`) & **Unity Input System** (`com.unity.inputsystem`) — installed via Unity Package Manager under Unity's package licenses.
