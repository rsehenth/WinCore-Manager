// usage: node --permission --allow-fs-read=<root> --allow-fs-write=<root> render.mjs <in.sculta> <out-base> <size> [view]
import { readFileSync, writeFileSync } from "node:fs";
import { loadSculta } from "../dl/package/lib/index.mjs";
const [src, out, size = "512", view = "top"] = process.argv.slice(2);
const s = (await loadSculta()).createSession();
const obs = s.eval(readFileSync(src, "utf-8"), { dialect: "pipe", strict: true });
if (!obs.ok) { console.error(obs.text, obs.error ?? ""); process.exit(3); }
writeFileSync(out + ".png", s.exportViewPngBytes({ scene: true, size: +size, view, transparent: true, labels: false }));
writeFileSync(out + ".glb", s.exportSceneBytes("glb"));
writeFileSync(out + ".obj", s.exportSceneBytes("obj"));
console.log(obs.text);
