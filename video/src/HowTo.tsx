import React from "react";
import {
  AbsoluteFill, Easing, Html5Audio, Img, Sequence, interpolate, spring, staticFile, useCurrentFrame, useVideoConfig,
} from "remotion";
import timing from "./timing.json";

// ---------- timing (scene lengths come from the voiceover; see timing.json) ----------
const FPS = 30;
const VOICE_DELAY = 10; // frames between a cut and the voice line
const v = (sec: number) => VOICE_DELAY + Math.round(sec * FPS); // a moment in the voice line, as a scene frame
const LEN = timing.scenes.map((s) => Math.round(s.sec * FPS));
const START = LEN.map((_, i) => LEN.slice(0, i).reduce((a, b) => a + b, 0));
export const totalFrames = () => LEN.reduce((a, b) => a + b, 0);

// ---------- look ----------
const C = { bg: "#0b0b0e", text: "#ececf0", muted: "#989aa2", faint: "#6c6e76", blue: "#3a88ff", red: "#d63a32", card: "#1b1b1e", border: "#3a3b42" };
const FONT = "'Segoe UI', 'Segoe UI Variable', system-ui, sans-serif";
const clamp = { extrapolateLeft: "clamp", extrapolateRight: "clamp" } as const;
const ease = Easing.bezier(0.22, 1, 0.36, 1);

// ---------- background: near-black with two slow, soft light blobs ----------
const Background: React.FC = () => {
  const f = useCurrentFrame();
  const a = Math.sin(f / 90) * 60, b = Math.cos(f / 110) * 50;
  return (
    <AbsoluteFill style={{ background: C.bg, overflow: "hidden" }}>
      <div style={{ position: "absolute", left: 1050 + a, top: -380 + b, width: 1300, height: 1000, borderRadius: "50%", background: "radial-gradient(closest-side, rgba(58,96,170,0.22), transparent)", filter: "blur(40px)" }} />
      <div style={{ position: "absolute", left: -300 - a, top: 600 - b, width: 1000, height: 800, borderRadius: "50%", background: "radial-gradient(closest-side, rgba(214,58,50,0.10), transparent)", filter: "blur(40px)" }} />
      <AbsoluteFill style={{ background: "radial-gradient(ellipse at center, transparent 55%, rgba(0,0,0,0.55))" }} />
    </AbsoluteFill>
  );
};

// ---------- the panel under a moving camera ----------
type Box = [number, number, number, number] | null; // in screenshot pixels (340 x 940)
type Key = { f: number; box: Box };
const B = 1.02;                      // base scale of the screenshot
const HOME = { x: 330, y: 50, s: 1 }; // full-panel framing
const FOCUS = { x: 560, y: 540 };     // where a zoomed region is centred

const camFor = (box: Box) => {
  if (!box) return HOME;
  const [x0, y0, x1, y1] = box;
  const s = Math.max(1, Math.min(2.05, 760 / ((x1 - x0) * B), 820 / ((y1 - y0) * B)));
  const cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
  return { x: FOCUS.x - cx * B * s, y: FOCUS.y - cy * B * s, s };
};

const useCamera = (keys: Key[]) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  let i = 0;
  while (i + 1 < keys.length && keys[i + 1].f <= f) i++;
  const to = camFor(keys[i].box);
  if (i === 0) return to;
  const from = camFor(keys[i - 1].box);
  const p = spring({ frame: f - keys[i].f, fps, config: { damping: 200, mass: 0.9 }, durationInFrames: 28 });
  return { x: from.x + (to.x - from.x) * p, y: from.y + (to.y - from.y) * p, s: from.s + (to.s - from.s) * p };
};

type Pt = { f: number; x: number; y: number; click?: boolean };

const Panel: React.FC<{ src: string; cam: Key[]; spot?: { box: [number, number, number, number]; from: number }; cursor?: Pt[]; children?: React.ReactNode }> = ({ src, cam, spot, cursor, children }) => {
  const f = useCurrentFrame();
  const c = useCamera(cam);
  const k = B * c.s;
  const spotIn = spot ? interpolate(f, [spot.from, spot.from + 12], [0, 1], clamp) : 0;
  return (
    <AbsoluteFill>
      <div style={{ position: "absolute", left: 0, top: 0, transformOrigin: "0 0", transform: `translate(${c.x}px, ${c.y}px) scale(${k})` }}>
        <div style={{ position: "relative", width: 340, height: 940, borderRadius: 18, boxShadow: "0 30px 80px rgba(0,0,0,0.65), 0 0 0 1px rgba(255,255,255,0.06)", overflow: "hidden" }}>
          <Img src={staticFile(src)} style={{ width: 340, height: 940, display: "block" }} />
          {spot && (
            <div style={{ position: "absolute", left: spot.box[0] - 3, top: spot.box[1] - 3, width: spot.box[2] - spot.box[0] + 6, height: spot.box[3] - spot.box[1] + 6,
              borderRadius: 10, boxShadow: `0 0 0 2000px rgba(0,0,0,${0.55 * spotIn})`, outline: `${2.4 / c.s}px solid rgba(58,136,255,${spotIn})`, outlineOffset: 1 }} />
          )}
        </div>
        {children}
        {cursor && <Cursor pts={cursor} scale={1 / k} />}
      </div>
    </AbsoluteFill>
  );
};

// ---------- mouse cursor: eased moves, a press and a ripple on click ----------
const Cursor: React.FC<{ pts: Pt[]; scale: number }> = ({ pts, scale }) => {
  const f = useCurrentFrame();
  let i = 0;
  while (i + 1 < pts.length && pts[i + 1].f <= f) i++;
  let x = pts[i].x, y = pts[i].y;
  if (i + 1 < pts.length) {
    const a = pts[i], b = pts[i + 1];
    const moveStart = Math.max(a.f, b.f - 22);
    const p = interpolate(f, [moveStart, b.f], [0, 1], { ...clamp, easing: Easing.bezier(0.45, 0, 0.2, 1) });
    // a slight arc, like a real hand
    const arc = Math.sin(p * Math.PI) * -18;
    x = a.x + (b.x - a.x) * p; y = a.y + (b.y - a.y) * p + arc * scale;
  }
  const clicks = pts.filter((p) => p.click && f >= p.f && f < p.f + 18);
  const press = pts.some((p) => p.click && f >= p.f && f < p.f + 5) ? 0.82 : 1;
  const appear = interpolate(f, [pts[0].f, pts[0].f + 8], [0, 1], clamp);
  return (
    <>
      {clicks.map((p) => {
        const t = (f - p.f) / 18;
        return <div key={p.f} style={{ position: "absolute", left: p.x, top: p.y, width: 0, height: 0 }}>
          <div style={{ position: "absolute", left: -40 * scale * t, top: -40 * scale * t, width: 80 * scale * t, height: 80 * scale * t, borderRadius: "50%",
            border: `${3 * scale}px solid rgba(58,136,255,${1 - t})`, background: `rgba(58,136,255,${0.18 * (1 - t)})` }} />
        </div>;
      })}
      <svg width={30} height={36} viewBox="0 0 30 36" style={{ position: "absolute", left: x, top: y, opacity: appear, transformOrigin: "0 0",
        transform: `scale(${scale * press * 1.25})`, filter: "drop-shadow(0 4px 6px rgba(0,0,0,0.6))", overflow: "visible" }}>
        <path d="M2 2 L2 27 L8.5 21 L13 32 L17.5 30 L13 19.5 L22 19.5 Z" fill="#fff" stroke="#111" strokeWidth={1.6} strokeLinejoin="round" />
      </svg>
    </>
  );
};

// ---------- text ----------
const Words: React.FC<{ text: string; from: number; size: number; weight?: number; color?: string; stagger?: number }> = ({ text, from, size, weight = 600, color = C.text, stagger = 3 }) => {
  const f = useCurrentFrame();
  return (
    <div style={{ fontSize: size, fontWeight: weight, color, lineHeight: 1.18, letterSpacing: size > 50 ? -1 : 0 }}>
      {text.split(" ").map((w, i) => {
        const p = interpolate(f, [from + i * stagger, from + i * stagger + 14], [0, 1], { ...clamp, easing: ease });
        return <span key={i} style={{ display: "inline-block", marginRight: size * 0.26, opacity: p, transform: `translateY(${(1 - p) * 26}px)`, filter: `blur(${(1 - p) * 8}px)` }}>{w}</span>;
      })}
    </div>
  );
};

const Caption: React.FC<{ label?: string; title: string; body?: string; from?: number; x?: number; y?: number; width?: number }> = ({ label, title, body, from = 6, x = 1000, y = 330, width = 820 }) => {
  const f = useCurrentFrame();
  const bar = interpolate(f, [from, from + 16], [0, 1], { ...clamp, easing: ease });
  return (
    <div style={{ position: "absolute", left: x, top: y, width, fontFamily: FONT }}>
      {label && <div style={{ display: "flex", alignItems: "center", gap: 14, marginBottom: 18 }}>
        <div style={{ width: 40 * bar, height: 3, background: C.blue, borderRadius: 2 }} />
        <div style={{ fontSize: 26, fontWeight: 600, color: C.blue, letterSpacing: 3, opacity: bar }}>{label.toUpperCase()}</div>
      </div>}
      <Words text={title} from={from + 2} size={74} />
      {body && <div style={{ marginTop: 26 }}><Words text={body} from={from + 12} size={34} weight={400} color={C.muted} stagger={1.5} /></div>}
    </div>
  );
};

// Gooey morph between words (blur + alpha threshold), then crisp text once it settles.
const Morph: React.FC<{ words: string[]; at: number[]; size: number; color?: string; align?: "left" | "center"; dur?: number }> = ({ words, at, size, color = C.text, align = "center", dur = 16 }) => {
  const f = useCurrentFrame();
  let i = 0;
  while (i + 1 < words.length && at[i + 1] <= f) i++;
  const t = i === 0 ? 1 : Math.min(1, (f - at[i]) / dur);
  const style = (w: string, blur: number, op: number): React.CSSProperties => ({
    position: "absolute", left: 0, right: 0, top: 0, textAlign: align, fontSize: size, fontWeight: 700, color, letterSpacing: -2, whiteSpace: "nowrap",
    filter: blur > 0.01 ? `blur(${Math.min(blur, 60)}px)` : undefined, opacity: op,
  });
  const appear = interpolate(f, [at[0], at[0] + 12], [0, 1], clamp);
  const morphing = t < 1;
  return (
    <div style={{ position: "relative", height: size * 1.25, fontFamily: FONT, filter: morphing ? "url(#goo)" : undefined, opacity: appear }}>
      <svg width={0} height={0} style={{ position: "absolute" }}>
        <filter id="goo"><feColorMatrix in="SourceGraphic" type="matrix" values="1 0 0 0 0  0 1 0 0 0  0 0 1 0 0  0 0 0 255 -140" /></filter>
      </svg>
      {morphing && <div style={style(words[i - 1], 8 / Math.max(1 - t, 0.001) - 8, Math.pow(1 - t, 0.4))}>{words[i - 1]}</div>}
      <div style={style(words[i], morphing ? 8 / Math.max(t, 0.001) - 8 : 0, morphing ? Math.pow(t, 0.4) : 1)}>{words[i]}</div>
    </div>
  );
};

// Subtitle line at the bottom, so it works with the sound off too.
const Sub: React.FC<{ text: string }> = ({ text }) => {
  const f = useCurrentFrame();
  const { durationInFrames } = useVideoConfig();
  const o = interpolate(f, [4, 14, durationInFrames - 10, durationInFrames - 2], [0, 1, 1, 0], clamp);
  return (
    <div style={{ position: "absolute", left: 0, right: 0, bottom: 52, display: "flex", justifyContent: "center", opacity: o }}>
      <div style={{ fontFamily: FONT, fontSize: 28, color: "#d8d8de", background: "rgba(0,0,0,0.55)", padding: "10px 22px", borderRadius: 12, maxWidth: 1400, textAlign: "center", backdropFilter: "blur(6px)" }}>{text}</div>
    </div>
  );
};

// Scene wrapper: zoom-blur in, fade/blur out (the cut style), plus its voice line.
const Scene: React.FC<{ i: number; sub: string; children: React.ReactNode; whip?: boolean }> = ({ i, sub, children, whip }) => {
  const f = useCurrentFrame();
  const { durationInFrames: d } = useVideoConfig();
  const inP = interpolate(f, [0, 12], [0, 1], { ...clamp, easing: ease });
  const outP = interpolate(f, [d - 9, d], [0, 1], { ...clamp, easing: Easing.in(Easing.cubic) });
  const audio = (timing.scenes[i]?.audio ?? null) as string | null; // i = -1: an inner cut with no voice line
  const tx = whip ? (1 - inP) * 260 - outP * 260 : 0;
  return (
    <AbsoluteFill style={{ opacity: Math.min(inP, 1 - outP), transform: `translateX(${tx}px) scale(${1.06 - 0.06 * inP + 0.04 * outP})`, filter: `blur(${(1 - inP) * 14 + outP * 10}px)` }}>
      {children}
      {sub && <Sub text={sub} />}
      {audio && <Sequence from={VOICE_DELAY}><Html5Audio src={staticFile(audio)} /></Sequence>}
    </AbsoluteFill>
  );
};

// small UI bits for the explainer scenes
const Tag: React.FC<{ text: string; kind: "you" | "them" | "draft" | "update"; from: number }> = ({ text, kind, from }) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  const p = spring({ frame: f - from, fps, config: { damping: 14, stiffness: 160 } });
  const look = { you: { bg: "#ececf0", fg: "#141416", bd: "#ececf0" }, them: { bg: C.red, fg: "#fff", bd: C.red }, draft: { bg: "transparent", fg: C.text, bd: C.text }, update: { bg: "#26262a", fg: C.text, bd: C.border } }[kind];
  return (
    <div style={{ display: "inline-flex", alignItems: "center", gap: 10, padding: "8px 18px", borderRadius: 999, background: look.bg, color: look.fg, border: `2px solid ${look.bd}`,
      fontFamily: FONT, fontWeight: 700, fontSize: 26, transform: `scale(${p})`, opacity: Math.min(1, p * 1.5), marginRight: 16, marginBottom: 16 }}>
      {kind !== "update" && <span style={{ width: 9, height: 9, borderRadius: 9, background: look.fg }} />}{text}
    </div>
  );
};

const FileCard: React.FC<{ name: string; x: number; y: number; shake?: number }> = ({ name, x, y, shake = 0 }) => (
  <div style={{ position: "absolute", left: x + shake, top: y, width: 420, padding: 26, borderRadius: 22, background: "rgba(30,30,34,0.92)", border: `1px solid ${C.border}`,
    boxShadow: "0 30px 80px rgba(0,0,0,0.5)", display: "flex", alignItems: "center", gap: 22, fontFamily: FONT }}>
    {/* the part's real thumbnail, cropped out of the panel screenshot */}
    <div style={{ width: 70, height: 70, borderRadius: 16, overflow: "hidden", position: "relative", background: "#fff", flexShrink: 0 }}>
      <Img src={staticFile("preview.png")} style={{ position: "absolute", width: 340 * 2.06, left: -19 * 2.06, top: -182 * 2.06 }} />
    </div>
    <div><div style={{ color: C.text, fontSize: 32, fontWeight: 600 }}>{name}</div><div style={{ color: C.muted, fontSize: 22 }}>v1 · shared part</div></div>
  </div>
);

const Avatar: React.FC<{ letter: string; color: string; x: number; y: number; label: string }> = ({ letter, color, x, y, label }) => (
  <div style={{ position: "absolute", left: x, top: y, display: "flex", flexDirection: "column", alignItems: "center", gap: 10, fontFamily: FONT }}>
    <div style={{ width: 92, height: 92, borderRadius: 92, background: color, color: "#fff", display: "flex", alignItems: "center", justifyContent: "center", fontSize: 40, fontWeight: 700, boxShadow: "0 12px 30px rgba(0,0,0,0.5)" }}>{letter}</div>
    <div style={{ color: C.muted, fontSize: 24 }}>{label}</div>
  </div>
);

const Key: React.FC<{ label: string; down: boolean; w?: number }> = ({ label, down, w = 120 }) => (
  <div style={{ width: w, height: 110, borderRadius: 18, background: down ? "#2a2a30" : "#1e1e22", border: `2px solid ${down ? C.blue : C.border}`, color: C.text,
    display: "flex", alignItems: "center", justifyContent: "center", fontFamily: FONT, fontSize: 38, fontWeight: 600,
    boxShadow: down ? "0 2px 0 #0a0a0c" : "0 10px 0 #0a0a0c", transform: `translateY(${down ? 8 : 0}px)` }}>{label}</div>
);

// =====================================================================================
const S0_Intro: React.FC<{ d: number }> = ({ d }) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  const hit = v(3.45);
  const go = (from: number) => spring({ frame: f - from, fps, config: { damping: 12, stiffness: 90 } });
  const you = interpolate(go(8), [0, 1], [-420, 520]), bob = interpolate(go(14), [0, 1], [2200, 1300]);
  const shake = f > hit && f < hit + 16 ? Math.sin((f - hit) * 2.4) * 14 * (1 - (f - hit) / 16) : 0;
  const morphAt = v(6.0);
  const scene1Out = interpolate(f, [morphAt - 14, morphAt], [1, 0], clamp);
  const flash = interpolate(f, [hit, hit + 3, hit + 14], [0, 0.35, 0], clamp);
  return (
    <AbsoluteFill style={{ fontFamily: FONT }}>
      <AbsoluteFill style={{ opacity: scene1Out, filter: `blur(${(1 - scene1Out) * 12}px)` }}>
        <Avatar letter="Y" color={C.red} x={you} y={430} label="You" />
        <Avatar letter="B" color="#3e3e44" x={bob} y={430} label="Bob" />
        <FileCard name="Gear_32T.SLDPRT" x={750} y={440} shake={shake} />
        <div style={{ position: "absolute", top: 640, left: 0, right: 0, textAlign: "center", opacity: interpolate(f, [hit + 4, hit + 14], [0, 1], clamp) }}>
          <span style={{ color: C.red, fontSize: 44, fontWeight: 700 }}>Two saves. One part. Someone's work is gone.</span>
        </div>
        <AbsoluteFill style={{ background: C.red, opacity: flash }} />
      </AbsoluteFill>
      <div style={{ position: "absolute", top: 380, left: 0, right: 0 }}>
        <Morph words={["Overwritten.", "SolidSync"]} at={[morphAt - 1, morphAt + 10]} size={150} />
        <div style={{ textAlign: "center", marginTop: 26, opacity: interpolate(f, [v(7.95), v(7.95) + 16], [0, 1], clamp), transform: `translateY(${interpolate(f, [v(7.95), v(7.95) + 16], [20, 0], clamp)}px)` }}>
          <span style={{ fontSize: 40, color: C.muted }}>Teamwork for SOLIDWORKS</span>
        </div>
      </div>
    </AbsoluteFill>
  );
};

const S1_Panel: React.FC<{ d: number }> = ({ d }) => {
  const f = useCurrentFrame();
  const slide = interpolate(f, [0, 26], [1, 0], { ...clamp, easing: ease });
  const zoom = Math.round(d * 0.5);
  return (
    <AbsoluteFill style={{ transform: `translateX(${slide * 500}px)` }}>
      <Panel src="preview.png" cam={[{ f: 0, box: null }, { f: zoom, box: [0, 0, 340, 100] }]} spot={{ box: [0, 0, 340, 100], from: zoom + 8 }}
        cursor={[{ f: zoom - 10, x: 330, y: 260 }, { f: zoom + 30, x: 300, y: 70 }]} />
      <Caption label="Step 1" title="One panel, right inside SOLIDWORKS" body="Your project, that you're live, and who's online." />
    </AbsoluteFill>
  );
};

const S2_Locks: React.FC<{ d: number }> = () => (
  <AbsoluteFill>
    <Panel src="preview.png" cam={[{ f: 0, box: [0, 0, 340, 100] }, { f: 4, box: [8, 106, 332, 142] }]} spot={{ box: [8, 106, 332, 142], from: 14 }}
      cursor={[{ f: 10, x: 250, y: 160 }, { f: 40, x: 300, y: 126 }, { f: 80, x: 250, y: 126 }]} />
    <Caption label="Step 2" title="See who's editing what" body="Red means a teammate has it." />
  </AbsoluteFill>
);

const S3_Rack: React.FC<{ d: number }> = () => {
  return (
    <AbsoluteFill>
      <Panel src="preview.png" cam={[{ f: 0, box: [8, 106, 332, 142] }, { f: 4, box: [14, 484, 326, 700] }]} spot={{ box: [14, 484, 326, 700], from: 14 }}
        cursor={[{ f: 10, x: 180, y: 520 }, { f: v(4.1), x: 250, y: 586 }, { f: v(6.2), x: 290, y: 630 }, { f: v(8.1), x: 245, y: 647 }, { f: v(10.3), x: 300, y: 617 }]} />
      <Caption label="Your files" title="Every part gets a tag" from={4} y={250} />
      <div style={{ position: "absolute", left: 1000, top: 470, width: 820 }}>
        <Tag text="YOU" kind="you" from={v(4.1)} />
        <Tag text="BOB" kind="them" from={v(6.2)} />
        <Tag text="DRAFT" kind="draft" from={v(8.1)} />
        <Tag text="↓ v2 waiting" kind="update" from={v(10.3)} />
      </div>
    </AbsoluteFill>
  );
};

const S4_Lock: React.FC<{ d: number }> = ({ d }) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  const click = Math.round(d * 0.45);
  const pop = spring({ frame: f - click - 4, fps, config: { damping: 11, stiffness: 140 } });
  return (
    <AbsoluteFill>
      <Panel src="preview.png" cam={[{ f: 0, box: [14, 484, 326, 700] }, { f: 4, box: [20, 334, 322, 404] }]} spot={{ box: [20, 334, 322, 404], from: 14 }}
        cursor={[{ f: 10, x: 150, y: 420 }, { f: click, x: 275, y: 368, click: true }, { f: click + 40, x: 300, y: 395 }]}>
        <div style={{ position: "absolute", left: 230, top: 300, transform: `scale(${pop})`, transformOrigin: "50% 100%", padding: "4px 10px", borderRadius: 999,
          background: C.blue, color: "#fff", fontFamily: FONT, fontSize: 11, fontWeight: 700, whiteSpace: "nowrap", opacity: Math.min(1, pop) }}>✓ It's yours</div>
      </Panel>
      <div style={{ position: "absolute", left: 1000, top: 330, width: 820, fontFamily: FONT }}>
        <div style={{ fontSize: 26, fontWeight: 600, color: C.blue, letterSpacing: 3, marginBottom: 18 }}>STEP 3 · HIT LOCK</div>
        <Morph words={["Read-only", "Yours to edit"]} at={[4, click + 6]} size={86} align="left" />
        <div style={{ marginTop: 22 }}><Words text="Nobody else can save it while it's yours." from={14} size={34} weight={400} color={C.muted} stagger={1.5} /></div>
      </div>
    </AbsoluteFill>
  );
};

const S5_Save: React.FC<{ d: number }> = ({ d }) => {
  const f = useCurrentFrame();
  const press = Math.round(d * 0.12);
  const down = f >= press && f < press + 8;
  const hist = Math.round(d * 0.7);
  return (
    <AbsoluteFill>
      <Panel src="preview.png" cam={[{ f: 0, box: [20, 334, 322, 404] }, { f: 4, box: [10, 700, 330, 810] }]} spot={{ box: [20, 770, 322, 802], from: hist - 20 }}
        cursor={[{ f: 10, x: 120, y: 760 }, { f: hist, x: 215, y: 787, click: true }, { f: hist + 40, x: 230, y: 800 }]} />
      <Caption label="Step 4" title="Then just save like normal" body="Every save is a new version. Teammates' copies reload by themselves. History brings old ones back." y={200} />
      <div style={{ position: "absolute", left: 1000, top: 640, display: "flex", alignItems: "center", gap: 20 }}>
        <Key label="Ctrl" down={down} w={150} /><span style={{ color: C.muted, fontSize: 40, fontFamily: FONT }}>+</span><Key label="S" down={down} />
        <div style={{ marginLeft: 40, width: 260 }}>
          <Morph words={["v1", "v2", "v3"]} at={[0, press + 4, press + 40]} size={96} color={C.blue} align="left" />
        </div>
      </div>
    </AbsoluteFill>
  );
};

const S6_Bench: React.FC<{ d: number }> = ({ d }) => {
  const click = Math.round(d * 0.6);
  return (
    <AbsoluteFill>
      <Panel src="preview.png" cam={[{ f: 0, box: [10, 700, 330, 810] }, { f: 4, box: [14, 150, 326, 272] }]} spot={{ box: [14, 150, 326, 272], from: 14 }}
        cursor={[{ f: 10, x: 160, y: 300 }, { f: click, x: 282, y: 200, click: true }, { f: click + 40, x: 300, y: 230 }]} />
      <Caption label="Step 5" title="Your bench" body="Everything you're working on. Done? Hit Release so someone else can take it." />
    </AbsoluteFill>
  );
};

const S7_Nudge: React.FC<{ d: number }> = ({ d }) => {
  const click = Math.round(d * 0.62);
  return (
    <AbsoluteFill>
      <Panel src="preview-3.png" cam={[{ f: 0, box: null }, { f: 10, box: [10, 112, 330, 210] }]} spot={{ box: [10, 114, 330, 208], from: 20 }}
        cursor={[{ f: 14, x: 220, y: 260 }, { f: click, x: 88, y: 179, click: true }, { f: click + 40, x: 110, y: 200 }]} />
      <Caption label="Step 6" title="When someone's waiting" body="You get a heads-up. One click on Release now, and it's theirs." />
    </AbsoluteFill>
  );
};

const S8_Find: React.FC<{ d: number }> = ({ d }) => {
  const f = useCurrentFrame();
  const half = v(2.8);
  const typed = Math.round(d * 0.16);
  const tabClick = Math.round(d * 0.66);
  const swap = interpolate(f, [typed, typed + 6], [0, 1], clamp);
  return (
    <AbsoluteFill>
      <Sequence durationInFrames={half}>
        <AbsoluteFill>
          <Panel src="preview.png" cam={[{ f: 0, box: [14, 150, 326, 272] }, { f: 4, box: [16, 400, 326, 560] }]}
            cursor={[{ f: 8, x: 200, y: 470 }, { f: typed - 6, x: 120, y: 422, click: true }]} />
          <AbsoluteFill style={{ opacity: swap }}>
            <Panel src="preview-2.png" cam={[{ f: 0, box: [16, 400, 326, 560] }]} spot={{ box: [16, 404, 326, 560], from: typed + 4 }} />
          </AbsoluteFill>
        </AbsoluteFill>
      </Sequence>
      <Sequence from={half}>
        <Scene i={-1} sub="" whip><Panel src="preview-4.png" cam={[{ f: 0, box: [16, 440, 326, 700] }]} spot={{ box: [16, 446, 326, 700], from: 10 }}
          cursor={[{ f: 4, x: 200, y: 560 }, { f: tabClick - half, x: 282, y: 462, click: true }, { f: tabClick - half + 30, x: 150, y: 505 }]} /></Scene>
      </Sequence>
      <div style={{ position: "absolute", left: 1000, top: 330, width: 820, fontFamily: FONT }}>
        <div style={{ fontSize: 26, fontWeight: 600, color: C.blue, letterSpacing: 3, marginBottom: 18 }}>FIND & ORGANISE</div>
        <Morph words={["Search", "Projects"]} at={[4, half + 4]} size={96} align="left" />
        <div style={{ marginTop: 22, position: "relative", height: 100 }}>
          <div style={{ position: "absolute", opacity: interpolate(f, [half - 8, half], [1, 0], clamp) }}><Words text="Type part of a name. Any part, in a second." from={12} size={34} weight={400} color={C.muted} stagger={1.5} /></div>
          {f >= half && <div style={{ position: "absolute" }}><Words text="Keep your robot and your car completely separate." from={half + 8} size={34} weight={400} color={C.muted} stagger={1.5} /></div>}
        </div>
      </div>
    </AbsoluteFill>
  );
};

const S9_Install: React.FC<{ d: number }> = ({ d }) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  const steps = [
    { icon: "ZIP", title: "Unzip", body: "SolidSync-addin.zip" },
    { icon: "CMD", title: "Double-click", body: "install-user.cmd" },
    { icon: "SW", title: "Restart & sign in", body: "SOLIDWORKS · Settings" },
  ];
  const at = steps.map((_, i) => Math.round(d * (0.12 + i * 0.22)));
  const dbl = at[1] + 8;
  return (
    <AbsoluteFill style={{ fontFamily: FONT }}>
      <div style={{ position: "absolute", top: 170, left: 0, right: 0, textAlign: "center" }}>
        <div style={{ fontSize: 26, fontWeight: 600, color: C.blue, letterSpacing: 3, marginBottom: 14 }}>SET IT UP</div>
        <Words text="Three steps. No admin needed." from={2} size={74} />
      </div>
      {steps.map((s, i) => {
        const p = spring({ frame: f - at[i], fps, config: { damping: 14, stiffness: 110 } });
        const done = f > at[i] + 24;
        const x = 270 + i * 470;
        return (
          <div key={i} style={{ position: "absolute", left: x, top: 430, width: 410, height: 300, borderRadius: 26, background: "rgba(28,28,32,0.95)", border: `1px solid ${done ? C.blue : C.border}`,
            transform: `translateY(${(1 - p) * 120}px) scale(${0.9 + 0.1 * p})`, opacity: Math.min(1, p * 1.4), padding: 34, boxSizing: "border-box", boxShadow: "0 30px 80px rgba(0,0,0,0.5)" }}>
            <div style={{ width: 86, height: 86, borderRadius: 20, background: i === 2 ? C.red : "#2b2b31", color: "#fff", display: "flex", alignItems: "center", justifyContent: "center", fontSize: 26, fontWeight: 800 }}>{s.icon}</div>
            <div style={{ color: C.text, fontSize: 40, fontWeight: 600, marginTop: 30 }}>{s.title}</div>
            <div style={{ color: C.muted, fontSize: 26, marginTop: 8 }}>{s.body}</div>
            <div style={{ position: "absolute", right: 30, top: 30, width: 44, height: 44, borderRadius: 44, background: C.blue, color: "#fff", fontSize: 26, display: "flex", alignItems: "center", justifyContent: "center",
              transform: `scale(${done ? spring({ frame: f - at[i] - 24, fps, config: { damping: 10 } }) : 0})` }}>✓</div>
          </div>
        );
      })}
      <div style={{ position: "absolute", left: 0, top: 0 }}>
        <Cursor pts={[{ f: at[1] - 20, x: 1000, y: 900 }, { f: dbl - 4, x: 790, y: 520, click: true }, { f: dbl + 4, x: 790, y: 520, click: true }, { f: at[2] + 20, x: 1270, y: 520, click: true }]} scale={1.4} />
      </div>
    </AbsoluteFill>
  );
};

const S10_Outro: React.FC<{ d: number }> = ({ d }) => {
  const f = useCurrentFrame();
  const beats = [v(0), v(0.9), v(1.55), v(2.15), v(3.35)];
  return (
    <AbsoluteFill style={{ fontFamily: FONT }}>
      <div style={{ position: "absolute", top: 390, left: 0, right: 0 }}>
        <Morph words={["Lock.", "Edit.", "Save.", "Release.", "SolidSync"]} at={beats} size={160} dur={10} />
        <div style={{ textAlign: "center", marginTop: 30, opacity: interpolate(f, [beats[4] + 16, beats[4] + 30], [0, 1], clamp) }}>
          <span style={{ fontSize: 40, color: C.muted }}>Teamwork for SOLIDWORKS</span>
        </div>
      </div>
    </AbsoluteFill>
  );
};

const SCENES: { C: React.FC<{ d: number }>; sub: string; whip?: boolean }[] = [
  { C: S0_Intro, sub: "Ever had two people edit the same SOLIDWORKS part, and lose a whole afternoon of work? This is SolidSync." },
  { C: S1_Panel, sub: "Everything lives in one panel, right inside SOLIDWORKS: your project, that you're live, and who's online." },
  { C: S2_Locks, sub: "This bar shows who's editing what. Red means a teammate has it.", whip: true },
  { C: S3_Rack, sub: "Every part gets a tag: You, Bob, Draft, and an arrow when a newer version is waiting." },
  { C: S4_Lock, sub: "To edit a part, open it and hit Lock. Nobody else can save it while it's yours.", whip: true },
  { C: S5_Save, sub: "Then just save like normal. Every save is a new version, and History brings any old one back." },
  { C: S6_Bench, sub: "Everything you're working on sits on your bench. Done? Hit Release.", whip: true },
  { C: S7_Nudge, sub: "If a teammate needs your part, one click on Release now and it's theirs." },
  { C: S8_Find, sub: "Search finds any part in a second, and Projects keep your robot and your car apart.", whip: true },
  { C: S9_Install, sub: "Unzip, double-click install-user, restart SOLIDWORKS, sign in. That's it." },
  { C: S10_Outro, sub: "Lock. Edit. Save. Release. That's SolidSync." },
];

export const HowTo: React.FC = () => {
  const f = useCurrentFrame();
  const total = totalFrames();
  return (
    <AbsoluteFill style={{ fontFamily: FONT }}>
      <Background />
      {SCENES.map((s, i) => (
        <Sequence key={i} from={START[i]} durationInFrames={LEN[i]}>
          <Scene i={i} sub={s.sub} whip={s.whip}><s.C d={LEN[i]} /></Scene>
        </Sequence>
      ))}
      <div style={{ position: "absolute", left: 0, top: 0, height: 4, width: `${(f / total) * 100}%`, background: C.blue, opacity: 0.8 }} />
      <div style={{ position: "absolute", right: 64, top: 44, fontFamily: FONT, fontSize: 26, fontWeight: 600, color: C.faint }}>SolidSync 2.0</div>
    </AbsoluteFill>
  );
};
