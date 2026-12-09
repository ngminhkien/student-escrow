import assert from "node:assert/strict";
import { test } from "@playwright/test";
import { blinkScore, faceSize, HOLD_FRONT_MS, LivenessTracker, STEP_TIMEOUT_MS, yawRatio } from "../src/features/kyc/liveness";
import type { LivenessAction, Observation } from "../src/features/kyc/liveness";

// Three face-mesh points are enough: nose tip (1) between the cheek edges (234, 454), in unmirrored image coordinates.
function mesh(noseX: number, a = 0.4, b = 0.6) {
  const points = Array.from({ length: 478 }, () => ({ x: 0.5, y: 0.5 }));
  points[1] = { x: noseX, y: 0.5 }; points[234] = { x: a, y: 0.5 }; points[454] = { x: b, y: 0.5 };
  return points;
}

test("yaw is where the nose sits between the cheeks; turning to the user's left raises it", () => {
  assert.equal(yawRatio(mesh(0.5)), 0.5);
  assert.ok(yawRatio(mesh(0.57))! > 0.7);
  assert.ok(yawRatio(mesh(0.43))! < 0.3);
  // Cheek order in the mesh does not matter.
  assert.equal(yawRatio(mesh(0.45, 0.6, 0.4)), yawRatio(mesh(0.45)));
  assert.equal(yawRatio([]), undefined);
  assert.ok(Math.abs(faceSize(mesh(0.5))! - 0.2) < 1e-9);
});

test("a blink needs both eyes", () => {
  assert.equal(blinkScore([{ categoryName: "eyeBlinkLeft", score: 0.9 }, { categoryName: "eyeBlinkRight", score: 0.1 }]), 0.1);
  assert.equal(blinkScore([{ categoryName: "eyeBlinkLeft", score: 0.9 }]), undefined);
});

// Feeds the same observation every 50 ms for `ms`, collecting captured frame numbers.
function hold(tracker: LivenessTracker, clock: { t: number }, ms: number, o: Omit<Observation, "at">, frames: number[]) {
  for (const end = clock.t + ms; clock.t <= end; clock.t += 50) {
    const frame = tracker.push({ at: clock.t, ...o });
    if (frame !== null) frames.push(frame);
  }
}
const front = { faces: 1, yaw: 0.5, blink: 0.05, size: 0.25 };
const left = { ...front, yaw: 0.8 }, right = { ...front, yaw: 0.2 }, closed = { ...front, blink: 0.9 };

test("the challenges in the server's order give five frames: straight, one per challenge, straight", () => {
  const actions: LivenessAction[] = ["blink", "right", "left"];
  const tracker = new LivenessTracker(actions, 0), clock = { t: 0 }, frames: number[] = [];
  hold(tracker, clock, HOLD_FRONT_MS + 100, front, frames);
  assert.deepEqual(frames, [0]);
  assert.equal(tracker.hint, "Chớp mắt");
  // Turning first does nothing: the challenge is a blink.
  hold(tracker, clock, 500, left, frames);
  hold(tracker, clock, 100, front, frames);
  hold(tracker, clock, 100, closed, frames);
  hold(tracker, clock, 100, front, frames);
  assert.deepEqual(frames, [0, 1]);
  hold(tracker, clock, 400, front, frames);
  hold(tracker, clock, 400, right, frames);
  assert.deepEqual(frames, [0, 1, 2]);
  hold(tracker, clock, 400, left, frames);
  assert.deepEqual(frames, [0, 1, 2], "must come back to straight before the next challenge");
  hold(tracker, clock, 400, front, frames);
  hold(tracker, clock, 400, left, frames);
  hold(tracker, clock, HOLD_FRONT_MS + 100, front, frames);
  assert.deepEqual(frames, [0, 1, 2, 3, 4]);
  assert.ok(tracker.done);
  assert.equal(tracker.progress, 1);
});

test("a second face, no face or a face too far away pauses the check", () => {
  const tracker = new LivenessTracker(["left", "right", "blink"], 0), clock = { t: 0 }, frames: number[] = [];
  hold(tracker, clock, 1000, { ...front, faces: 2 }, frames);
  assert.equal(tracker.hint, "Chỉ để một người trong khung hình.");
  hold(tracker, clock, 1000, { ...front, size: 0.08 }, frames);
  assert.equal(tracker.hint, "Ngồi gần camera hơn.");
  hold(tracker, clock, 1000, { faces: 0 }, frames);
  assert.deepEqual(frames, []);
  // Eyes shut does not count as looking straight.
  hold(tracker, clock, 1000, closed, frames);
  assert.deepEqual(frames, []);
});

test("a step not done in time fails the attempt", () => {
  const tracker = new LivenessTracker(["left", "right", "blink"], 0), clock = { t: 0 }, frames: number[] = [];
  hold(tracker, clock, HOLD_FRONT_MS + 100, front, frames);
  hold(tracker, clock, STEP_TIMEOUT_MS + 100, front, frames);
  assert.equal(tracker.phase, "failed");
  assert.match(tracker.failure, /Quay mặt sang trái/);
});
