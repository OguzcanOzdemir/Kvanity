{
  const $ = id => document.getElementById(id);

  // ---- Live transmission. The codes are drawn exactly as Kvanity Sender would show them.
  const { total, message, frames } = TRANSMISSION;
  const canvas = $("code"), pen = canvas.getContext("2d");
  const cells = Array.from({ length: total }, () => $("squares").appendChild(document.createElement("li")));
  // The page's own reader misses two codes in the first loop, to show how the second one fills them in.
  const perLoop = frames.length / 4, missed = new Set(frames.map((f, i) => i).filter(i => i < perLoop && (frames[i][0] === 1 || frames[i][0] === 4)));
  let at = 0, got = new Set(), done = 0, timer = 0;

  const draw = ([, size, data]) => {
    const bits = atob(data), quiet = 4, scale = Math.floor(800 / (size + quiet * 2));
    canvas.width = canvas.height = scale * (size + quiet * 2);
    pen.fillStyle = "#fff"; pen.fillRect(0, 0, canvas.width, canvas.height);
    pen.fillStyle = "#000";
    for (let i = 0; i < size * size; i++)
      if (bits.charCodeAt(i >> 3) >> (7 - i % 8) & 1) pen.fillRect((i % size + quiet) * scale, (Math.floor(i / size) + quiet) * scale, scale, scale);
  };

  const step = () => {
    if (done && ++done > 24) { got = new Set(); done = 0; at = 0; }
    draw(frames[at]);
    if (!missed.has(at) || done) got.add(frames[at][0]);
    at = (at + 1) % frames.length;
    const count = cells.filter((c, i) => { c.className = got.has(i) ? "on" : ""; return got.has(i); }).length;
    if (count === total && !done) done = 1;
    const gaps = cells.map((c, i) => i + 1).filter(i => !got.has(i - 1));
    $("status").textContent = done ? "Received and checked" : `${count} of ${total} codes`;
    $("message").textContent = done ? message : at >= perLoop || count > 3 ? `Still missing ${gaps.join(", ")}` : "";
  };

  const play = on => {
    clearInterval(timer);
    timer = on ? setInterval(step, 333) : 0;
    $("toggle").textContent = on ? "Pause" : "Play";
  };
  $("toggle").onclick = () => play(!timer);
  step();
  play(!matchMedia("(prefers-reduced-motion: reduce)").matches);

  // ---- Three loops with one code in four lost
  let seed = 11;
  const random = () => (seed = seed * 16807 % 2147483647) / 2147483647;
  const have = new Array(100).fill(0);
  for (let loop = 1; loop <= 3; loop++) {
    have.forEach((h, i) => { if (!h && (loop === 3 || random() > .25)) have[i] = loop; });
    const box = document.createElement("section");
    box.innerHTML = `<b>Loop ${loop} <span>${have.filter(Boolean).length} of 100</span></b><div>${have.map(h => `<i class="${!h ? "" : h === loop && loop > 1 ? "new" : "old"}"></i>`).join("")}</div>`;
    $("loops").append(box);
  }

  // ---- Time to show 100 KB once: data codes plus one details code for every eight
  const rows = [["Reliable, 1 code", 160, 3, 1], ["Balanced, 1 code", 300, 4, 1], ["Fast, 1 code", 500, 8, 1], ["Balanced, 4 codes", 300, 4, 4], ["Balanced, 8 codes", 300, 4, 8]]
    .map(([name, bytes, speed, codes]) => {
      const data = Math.ceil(102400 / bytes);
      return [name, Math.ceil((data + Math.ceil(data / 8)) / codes) / speed];
    });
  const text = s => s < 100 ? `${Math.round(s)} seconds` : `${Math.round(s / 60)} minutes`;
  $("bars").innerHTML = rows.map(([name, s]) => `<dt>${name}${name.startsWith("Balanced, 1") ? " (default)" : ""}</dt><dd class="${name.startsWith("Balanced, 1") ? "now" : ""}" style="--w:${s / rows[0][1] * 68}%">${text(s)}</dd>`).join("");
}
