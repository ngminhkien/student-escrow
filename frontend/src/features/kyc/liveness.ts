// Plan 12.5 option A: watches MediaPipe Face Landmarker results and decides when each challenge is met and which
// frame to keep. Pure (no camera, no DOM) so the rules can be unit-tested; WebcamCheck feeds it one observation per frame.
// The browser's verdict only guides the user: the server judges the frames it receives (face models in 12c).

export type LivenessAction = "left" | "right" | "blink";
export type Point = { x: number; y: number };
export type Observation = { at: number; faces: number; yaw?: number; blink?: number; size?: number };
export type LivenessPhase = "align" | "action" | "return" | "final" | "done" | "failed";

// Face-mesh indices: nose tip and the two cheek edges.
const NOSE = 1, CHEEK_A = 234, CHEEK_B = 454;
export const FRONT_TOLERANCE = 0.1, TURN = 0.2, EYES_OPEN = 0.3, EYES_CLOSED = 0.55, MIN_FACE = 0.15;
export const HOLD_FRONT_MS = 600, HOLD_RETURN_MS = 300, HOLD_TURN_MS = 250, STEP_TIMEOUT_MS = 15000;

export const ACTION_LABELS: Record<LivenessAction, string> = { left: "Quay mặt sang trái", right: "Quay mặt sang phải", blink: "Chớp mắt" };

// Where the nose sits between the cheek edges, 0..1 in the camera's own (unmirrored) image: 0.5 is straight on.
// The camera faces the user, so turning to the user's left moves the nose to the image's right, above 0.5.
export function yawRatio(landmarks: Point[]): number | undefined {
  const nose = landmarks[NOSE], a = landmarks[CHEEK_A], b = landmarks[CHEEK_B];
  if (!nose || !a || !b) return undefined;
  const left = Math.min(a.x, b.x), width = Math.abs(a.x - b.x);
  return width < 1e-6 ? undefined : Math.min(1, Math.max(0, (nose.x - left) / width));
}

// Face width as a share of the frame width: too small means too far from the camera for a usable photo.
export function faceSize(landmarks: Point[]): number | undefined {
  const a = landmarks[CHEEK_A], b = landmarks[CHEEK_B];
  return a && b ? Math.abs(a.x - b.x) : undefined;
}

// Both eyes must close: a wink does not count. Blendshape scores run from 0 (open) to 1 (closed).
export function blinkScore(categories: { categoryName: string; score: number }[]): number | undefined {
  const left = categories.find(item => item.categoryName === "eyeBlinkLeft")?.score;
  const right = categories.find(item => item.categoryName === "eyeBlinkRight")?.score;
  return left === undefined || right === undefined ? undefined : Math.min(left, right);
}

const isFront = (o: Observation) =>
  o.yaw !== undefined && Math.abs(o.yaw - 0.5) <= FRONT_TOLERANCE && (o.blink ?? 0) < EYES_OPEN && (o.size ?? 0) >= MIN_FACE;

// Frames: 0 = straight before, 1..3 = one per challenge in order, 4 = straight after (LivenessRules.FrameCount on the server).
export class LivenessTracker {
  phase: LivenessPhase = "align";
  index = 0;
  hint = "Nhìn thẳng vào camera";
  failure = "";
  private stepStart: number;
  private holdSince: number | null = null;
  private eyesOpenSeen = false;
  private closedCaptured = false;

  constructor(readonly actions: LivenessAction[], start: number) { this.stepStart = start; }

  get done() { return this.phase === "done"; }
  get frameCount() { return this.actions.length + 2; }
  // Share of the five frames already taken.
  get progress() {
    const taken = { align: 0, action: this.index + 1, return: this.index + 2, final: this.actions.length + 1, done: this.frameCount, failed: 0 }[this.phase];
    return taken / this.frameCount;
  }

  // Returns the number of the frame to keep from this video frame, or null.
  push(o: Observation): number | null {
    if (this.phase === "done" || this.phase === "failed") return null;
    if (o.at - this.stepStart > STEP_TIMEOUT_MS) {
      this.failure = this.phase === "action" ? `Hết thời gian ở bước "${ACTION_LABELS[this.actions[this.index]]}".` : "Hết thời gian: chưa giữ được khuôn mặt nhìn thẳng.";
      this.phase = "failed";
      return null;
    }
    if (o.faces === 0) return this.pause("Không thấy khuôn mặt. Ngồi vào giữa khung hình.");
    if (o.faces > 1) return this.pause("Chỉ để một người trong khung hình.");
    if ((o.size ?? 0) < MIN_FACE) return this.pause("Ngồi gần camera hơn.");

    switch (this.phase) {
      case "align": return this.holdFront(o, HOLD_FRONT_MS, "Nhìn thẳng vào camera và giữ yên", () => { this.enter("action", 0, o.at); return 0; });
      case "return": return this.holdFront(o, HOLD_RETURN_MS, "Quay lại nhìn thẳng", () => { this.enter("action", this.index + 1, o.at); return null; });
      case "final": return this.holdFront(o, HOLD_FRONT_MS, "Nhìn thẳng vào camera lần cuối", () => { this.enter("done", this.index, o.at); this.hint = "Xong"; return this.frameCount - 1; });
      default: return this.act(o);
    }
  }

  private act(o: Observation): number | null {
    const action = this.actions[this.index];
    this.hint = ACTION_LABELS[action];
    if (action === "blink") {
      const score = o.blink ?? 0;
      if (score < EYES_OPEN) {
        if (this.closedCaptured) this.finishAction(o.at);
        else this.eyesOpenSeen = true;
      } else if (score > EYES_CLOSED && this.eyesOpenSeen && !this.closedCaptured) {
        // Keep the frame with the eyes shut; the step ends when they open again.
        this.closedCaptured = true;
        return this.index + 1;
      }
      return null;
    }
    const turned = o.yaw !== undefined && (action === "left" ? o.yaw >= 0.5 + TURN : o.yaw <= 0.5 - TURN);
    if (!turned) { this.holdSince = null; return null; }
    this.holdSince ??= o.at;
    if (o.at - this.holdSince < HOLD_TURN_MS) return null;
    const frame = this.index + 1;
    this.finishAction(o.at);
    return frame;
  }

  private finishAction(at: number) {
    this.enter(this.index === this.actions.length - 1 ? "final" : "return", this.index, at);
  }

  private holdFront(o: Observation, hold: number, hint: string, reached: () => number | null): number | null {
    this.hint = hint;
    if (!isFront(o)) { this.holdSince = null; return null; }
    this.holdSince ??= o.at;
    return o.at - this.holdSince >= hold ? reached() : null;
  }

  private pause(hint: string): null {
    this.hint = hint;
    this.holdSince = null;
    return null;
  }

  private enter(phase: LivenessPhase, index: number, at: number) {
    this.phase = phase;
    this.index = index;
    this.stepStart = at;
    this.holdSince = null;
    this.eyesOpenSeen = false;
    this.closedCaptured = false;
  }
}
