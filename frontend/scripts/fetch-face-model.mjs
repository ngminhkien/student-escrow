// Plan 12.5 option A: the webcam challenges run MediaPipe Face Landmarker in the browser. Its WASM ships in the npm
// package and the model is downloaded once; both are served from public/mediapipe (ignored by git) so the page
// never loads code or models from the Internet at run time. Run with `npm run models:face`; safe to re-run.
import { createHash } from "node:crypto";
import { copyFile, mkdir, readFile, readdir, rename, stat, writeFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = fileURLToPath(new URL("..", import.meta.url));
const target = path.join(root, "public", "mediapipe");
const wasmSource = path.join(root, "node_modules", "@mediapipe", "tasks-vision", "wasm");
const model = {
  url: "https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task",
  file: "face_landmarker.task",
  md5: "sOcnSQehZEQE/vZrKN1thQ=="
};

const md5 = bytes => createHash("md5").update(bytes).digest("base64");

await mkdir(path.join(target, "wasm"), { recursive: true });
for (const name of await readdir(wasmSource)) await copyFile(path.join(wasmSource, name), path.join(target, "wasm", name));

const modelPath = path.join(target, model.file);
const existing = await stat(modelPath).then(() => readFile(modelPath), () => null);
if (existing && md5(existing) === model.md5) {
  console.log("Face Landmarker model already present.");
} else {
  const response = await fetch(model.url);
  if (!response.ok) throw new Error(`Download failed: HTTP ${response.status}`);
  const bytes = Buffer.from(await response.arrayBuffer());
  if (md5(bytes) !== model.md5) throw new Error("Downloaded model does not match the expected checksum.");
  await writeFile(modelPath + ".part", bytes);
  await rename(modelPath + ".part", modelPath);
  console.log(`Face Landmarker model saved (${(bytes.length / 1024 / 1024).toFixed(1)} MB).`);
}
console.log(`MediaPipe assets ready in ${path.relative(process.cwd(), target) || "."}`);
