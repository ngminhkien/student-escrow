import { useEffect, useRef, useState } from "react";
import type { FaceLandmarker } from "@mediapipe/tasks-vision";
import { startLiveness, submitWebcam } from "../../services/account";
import { errorMessage } from "../../infrastructure/wallet/transactions";
import { ACTION_LABELS, blinkScore, faceSize, LivenessTracker, yawRatio } from "./liveness";
import type { Kyc, LivenessChallenge, RunAction } from "../../domain/types";

// Served from public/mediapipe (npm run models:face): nothing is fetched from the Internet while the check runs.
const WASM = "/mediapipe/wasm", MODEL = "/mediapipe/face_landmarker.task";
const MIN_SIDE = 640, DARK = 50, DARK_MS = 3000;

type Stage = "camera" | "loading" | "ready" | "running" | "sending" | "failed";

async function createLandmarker(): Promise<FaceLandmarker> {
  const vision = await import("@mediapipe/tasks-vision");
  const files = await vision.FilesetResolver.forVisionTasks(WASM);
  const options = (delegate: "GPU" | "CPU") => ({ baseOptions: { modelAssetPath: MODEL, delegate }, runningMode: "VIDEO" as const, numFaces: 2, outputFaceBlendshapes: true });
  // Iris Xe usually takes the GPU path; headless or blocked WebGL falls back to the CPU.
  try { return await vision.FaceLandmarker.createFromOptions(files, options("GPU")); }
  catch { return vision.FaceLandmarker.createFromOptions(files, options("CPU")); }
}

function grab(video: HTMLVideoElement): Promise<Blob> {
  const canvas = document.createElement("canvas");
  canvas.width = video.videoWidth; canvas.height = video.videoHeight;
  canvas.getContext("2d")!.drawImage(video, 0, 0);
  return new Promise((resolve, reject) => canvas.toBlob(blob => blob ? resolve(blob) : reject(new Error("Không chụp được khung hình.")), "image/jpeg", 0.92));
}

function brightness(video: HTMLVideoElement, canvas: HTMLCanvasElement): number {
  const context = canvas.getContext("2d", { willReadFrequently: true })!;
  context.drawImage(video, 0, 0, canvas.width, canvas.height);
  const { data } = context.getImageData(0, 0, canvas.width, canvas.height);
  let sum = 0;
  for (let i = 0; i < data.length; i += 4) sum += 0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2];
  return sum / (data.length / 4);
}

// Plan 12.5 option A: three challenges in the order the server chose, five frames kept. Any camera problem offers option B.
export default function WebcamCheck({ token, busy, run, onDone, onFallback }: { token: string; busy: boolean; run: RunAction; onDone: (kyc: Kyc) => void; onFallback: (reason: string) => void }) {
  const video = useRef<HTMLVideoElement>(null);
  const landmarker = useRef<FaceLandmarker | null>(null);
  const loop = useRef(0);
  const [stage, setStage] = useState<Stage>("camera");
  const [problem, setProblem] = useState("");
  const [dark, setDark] = useState(false);
  const [hint, setHint] = useState("");
  const [progress, setProgress] = useState(0);
  const [challenge, setChallenge] = useState<LivenessChallenge | null>(null);
  const [current, setCurrent] = useState(-1);

  useEffect(() => {
    let stream: MediaStream | null = null, cancelled = false;
    (async () => {
      if (!navigator.mediaDevices?.getUserMedia) throw new Error("Trình duyệt không hỗ trợ webcam.");
      try { stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "user", width: { ideal: 1280 }, height: { ideal: 720 } }, audio: false }); }
      catch (failure) {
        const name = (failure as DOMException)?.name;
        throw new Error(name === "NotAllowedError" ? "Bạn đã từ chối quyền dùng webcam." : name === "NotFoundError" ? "Không tìm thấy webcam." : "Không mở được webcam (có thể ứng dụng khác đang dùng).");
      }
      if (cancelled) return;
      const element = video.current!;
      element.srcObject = stream;
      await element.play();
      // Some cameras report a tiny placeholder size until the first real frame: wait up to 3 s for the real one.
      for (let waited = 0; Math.max(element.videoWidth, element.videoHeight) < MIN_SIDE && waited < 3000 && !cancelled; waited += 100)
        await new Promise(resolve => setTimeout(resolve, 100));
      if (cancelled) return;
      if (Math.max(element.videoWidth, element.videoHeight) < MIN_SIDE) throw new Error(`Webcam chỉ cho ảnh ${element.videoWidth}×${element.videoHeight}, cần cạnh dài ít nhất ${MIN_SIDE} px.`);
      setStage("loading");
      const model = await createLandmarker().catch(() => { throw new Error("Không tải được mô hình nhận diện khuôn mặt (chạy npm run models:face)."); });
      if (cancelled) { model.close(); return; }
      landmarker.current = model;
      setStage("ready");
    })().catch(failure => { if (!cancelled) { setProblem(errorMessage(failure)); setStage("failed"); } });
    return () => {
      cancelled = true;
      cancelAnimationFrame(loop.current);
      stream?.getTracks().forEach(track => track.stop());
      landmarker.current?.close();
      landmarker.current = null;
    };
  }, []);

  async function begin() {
    const element = video.current, model = landmarker.current;
    if (!element || !model) return;
    setProblem(""); setDark(false); setProgress(0);
    let ticket: LivenessChallenge;
    try { ticket = await startLiveness(token); }
    catch (failure) { setProblem(errorMessage(failure)); return; }
    setChallenge(ticket);
    setStage("running");
    const tracker = new LivenessTracker(ticket.actions, performance.now());
    const frames: Promise<Blob>[] = [];
    const sample = Object.assign(document.createElement("canvas"), { width: 32, height: 18 });
    let lastVideoTime = -1, lastLight = 0, darkSince: number | null = null;

    const tick = () => {
      const now = performance.now();
      if (element.currentTime !== lastVideoTime) {
        lastVideoTime = element.currentTime;
        const result = model.detectForVideo(element, now);
        const face = result.faceLandmarks[0];
        const capture = tracker.push({ at: now, faces: result.faceLandmarks.length, yaw: face && yawRatio(face), size: face && faceSize(face),
          blink: result.faceBlendshapes[0] && blinkScore(result.faceBlendshapes[0].categories) });
        if (capture !== null) frames[capture] = grab(element);
        if (now - lastLight > 500) {
          lastLight = now;
          const light = brightness(element, sample);
          darkSince = light < DARK ? darkSince ?? now : null;
          setDark(darkSince !== null && now - darkSince > DARK_MS);
        }
        setHint(tracker.hint);
        setProgress(tracker.progress);
        setCurrent(tracker.phase === "action" ? tracker.index : -1);
      }
      if (tracker.phase === "failed") { setProblem(tracker.failure); setStage("ready"); return; }
      if (tracker.done) { void send(ticket, frames); return; }
      loop.current = requestAnimationFrame(tick);
    };
    loop.current = requestAnimationFrame(tick);
  }

  async function send(ticket: LivenessChallenge, frames: Promise<Blob>[]) {
    setStage("sending");
    await run("Gửi kiểm tra webcam", async () => {
      try { onDone(await submitWebcam(token, ticket.token, await Promise.all(frames))); }
      catch (failure) { setProblem(errorMessage(failure)); setStage("ready"); throw failure; }
    }, { inlineError: true });
  }

  const running = stage === "running";
  return <div className="webcam-check">
    <div className={`webcam-stage${running ? " running" : ""}`}>
      <video ref={video} className="webcam-video" muted playsInline aria-label="Hình từ webcam" />
      <div className="webcam-oval" aria-hidden="true" />
      {running && <p className="webcam-hint" role="status" aria-live="polite">{hint}</p>}
    </div>
    {running && challenge && <ol className="webcam-actions" aria-label="Thử thách">
      {challenge.actions.map((action, index) => <li key={action} className={index === current ? "current" : Math.round(progress * (challenge.actions.length + 2)) >= index + 2 ? "done" : ""}>{ACTION_LABELS[action]}</li>)}
    </ol>}
    {running && <progress max={1} value={progress} aria-label="Tiến độ" />}
    {stage === "camera" && <p className="muted" role="status">Đang mở webcam… Trình duyệt sẽ hỏi quyền dùng camera.</p>}
    {stage === "loading" && <p className="muted" role="status">Đang tải mô hình nhận diện khuôn mặt (chạy trên máy, không gửi hình đi đâu)…</p>}
    {stage === "sending" && <p className="muted" role="status">Đang gửi 5 khung hình…</p>}
    {dark && <p className="banner" role="alert">Hình quá tối. Bật thêm đèn hoặc quay mặt về phía nguồn sáng, hoặc dùng cách tải ảnh lên.</p>}
    {problem && <p className="banner" role="alert">{problem}</p>}
    <div className="row">
      {stage === "ready" && <button type="button" disabled={busy} onClick={() => void begin()}>{problem ? "Thử lại" : "Bắt đầu"}</button>}
      <button type="button" className="secondary" disabled={stage === "sending"} onClick={() => onFallback(stage === "failed" ? problem : "")}>Tải ảnh chân dung lên thay thế</button>
    </div>
  </div>;
}
