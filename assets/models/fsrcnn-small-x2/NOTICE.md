# FSRCNN-small x2 model attribution

Original implementation and pretrained `FSRCNN-small_x2.pb` distributed by Saafke/FSRCNN_Tensorflow under the repository's Apache License 2.0. LICENSE is retained in this directory.

Pinned upstream commit: `6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d`.

- Repository: https://github.com/Saafke/FSRCNN_Tensorflow
- Original model: https://github.com/Saafke/FSRCNN_Tensorflow/blob/6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d/models/FSRCNN-small_x2.pb
- Source: https://github.com/Saafke/FSRCNN_Tensorflow/blob/6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d/fsrcnn.py
- License: https://github.com/Saafke/FSRCNN_Tensorflow/blob/6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d/LICENSE

Changes by this engine, 2026-10-03: retained the original frozen GraphDef unchanged and copied its constants into a bounded little-endian float32 HWIO package with provenance hashes. C# and Vulkan implement only this model's fixed inference operators. The RGB output adapter uses bilinear RGB-minus-luminance reconstruction, differing from upstream's bicubic YCrCb example. No retraining or replacement of learned weights was performed.

The upstream source copy is retained as text for provenance; it is not an executable dependency of this engine. Training/evaluation datasets were not redistributed.
