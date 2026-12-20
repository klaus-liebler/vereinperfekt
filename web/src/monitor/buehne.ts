import {
	AdditiveBlending, AmbientLight, BufferAttribute, BufferGeometry, CanvasTexture, Color, CylinderGeometry, DirectionalLight, DoubleSide, Fog, IcosahedronGeometry, InstancedMesh, LinearFilter, LineBasicMaterial,
	LineSegments, Mesh, MeshBasicMaterial, MeshStandardMaterial, Object3D, PerspectiveCamera, PlaneGeometry, Points, PointsMaterial, RepeatWrapping, Scene, SphereGeometry, SRGBColorSpace, Vector3, WebGLRenderer,
} from "three";

const BREITE = 6, HOEHE = 2.6, TIEFE = 1.6, EINSCHLAG = 0.75;

/** Fußball: schwarze Fünfecke an den zwölf Ecken des Ikosaeders, Nähte dazwischen. */
function ballhaut(): CanvasTexture {
	const b = 512, h = 256, c = document.createElement("canvas");
	c.width = b; c.height = h;
	const k = c.getContext("2d")!, bild = k.createImageData(b, h), ecken: Vector3[] = [], p = new IcosahedronGeometry(1).getAttribute("position");
	for (let i = 0; i < p.count; i++) { const v = new Vector3().fromBufferAttribute(p, i); if (!ecken.some((e) => e.distanceTo(v) < 0.01)) ecken.push(v); }
	const v = new Vector3();
	for (let y = 0; y < h; y++) for (let x = 0; x < b; x++) {
		v.setFromSphericalCoords(1, (y + 0.5) / h * Math.PI, x / b * 2 * Math.PI + Math.PI / 2);
		const nah = ecken.map((e) => e.dot(v)).sort((a, c2) => c2 - a), fuenfeck = nah[0]! > 0.94, naht = nah[0]! - nah[1]! < 0.012 || Math.abs(nah[0]! - 0.94) < 0.004;
		const w = fuenfeck ? 22 : naht ? 120 : 246, i = (y * b + x) * 4;
		bild.data[i] = bild.data[i + 1] = bild.data[i + 2] = w;
		bild.data[i + 3] = 255;
	}
	k.putImageData(bild, 0, 0);
	const t = new CanvasTexture(c);
	t.colorSpace = SRGBColorSpace;
	t.minFilter = LinearFilter;
	return t;
}

/** Hallenboden mit Dielen. */
function boden(): CanvasTexture {
	const c = document.createElement("canvas");
	c.width = c.height = 256;
	const k = c.getContext("2d")!;
	for (let i = 0; i < 8; i++) { k.fillStyle = ["#1c5a3a", "#1a5436", "#1f6140", "#1b5738"][i % 4]!; k.fillRect(i * 32, 0, 31, 256); }
	const t = new CanvasTexture(c);
	t.wrapS = t.wrapT = RepeatWrapping;
	t.repeat.set(6, 6);
	t.colorSpace = SRGBColorSpace;
	return t;
}

/** Ein Schuss ins Netz mit Konfetti; läuft einmal durch. */
export class Buehne {
	private readonly zeichner: WebGLRenderer;
	private readonly szene = new Scene();
	private readonly kamera = new PerspectiveCamera(46, 16 / 9, 0.1, 60);
	private readonly ball: Mesh;
	private readonly netz: LineSegments;
	private readonly ruhelage: Float32Array;
	private readonly konfetti: InstancedMesh;
	private readonly schnipsel: { ort: Vector3; weg: Vector3; dreh: Vector3; achse: Vector3 }[] = [];
	private readonly funken: Points;
	private readonly treffer = new Vector3(1.35, 1.75, -TIEFE + 0.1);
	private bild = 0;
	private beginn = 0;
	private vorher = 0;

	constructor(private readonly flaeche: HTMLCanvasElement) {
		this.zeichner = new WebGLRenderer({ canvas: flaeche, antialias: true, alpha: true, powerPreference: "high-performance" });
		this.zeichner.setPixelRatio(Math.min(devicePixelRatio, 1.5));
		this.szene.fog = new Fog(0x07110c, 10, 26);
		this.szene.add(new AmbientLight(0xbfe5d0, 1.1));
		const sonne = new DirectionalLight(0xfff2d0, 2.6), seite = new DirectionalLight(0x7db5ff, 1.2);
		sonne.position.set(4, 8, 7);
		seite.position.set(-6, 3, 2);
		this.szene.add(sonne, seite);

		const flur = new Mesh(new PlaneGeometry(40, 40), new MeshStandardMaterial({ map: boden(), roughness: 0.55, metalness: 0.1 }));
		flur.rotation.x = -Math.PI / 2;
		const linie = new Mesh(new PlaneGeometry(40, 0.1), new MeshBasicMaterial({ color: 0xffffff }));
		linie.rotation.x = -Math.PI / 2;
		linie.position.y = 0.01;
		this.szene.add(flur, linie);

		const weiss = new MeshStandardMaterial({ color: 0xffffff, roughness: 0.35 });
		const stange = (laenge: number, x: number, y: number, quer = false) => { const m = new Mesh(new CylinderGeometry(0.07, 0.07, laenge, 16), weiss); m.position.set(x, y, 0); if (quer) m.rotation.z = Math.PI / 2; this.szene.add(m); };
		stange(HOEHE, -BREITE / 2, HOEHE / 2); stange(HOEHE, BREITE / 2, HOEHE / 2); stange(BREITE + 0.14, 0, HOEHE, true);

		this.netz = this.netzBauen();
		this.ruhelage = (this.netz.geometry.getAttribute("position").array as Float32Array).slice();
		this.ball = new Mesh(new SphereGeometry(0.34, 48, 32), new MeshStandardMaterial({ map: ballhaut(), roughness: 0.45 }));
		this.szene.add(this.netz, this.ball);

		this.konfetti = new InstancedMesh(new PlaneGeometry(0.13, 0.075), new MeshStandardMaterial({ side: DoubleSide, roughness: 0.6 }), 420);
		this.konfetti.frustumCulled = false;
		const farben = [0xffc940, 0x5fd08f, 0xffffff, 0x7db5ff, 0xff8a7a].map((f) => new Color(f));
		for (let i = 0; i < this.konfetti.count; i++) {
			const links = i % 2 === 0, z = Math.random;
			this.schnipsel.push({
				ort: new Vector3(links ? -5.2 : 5.2, 0.2, 2.5), weg: new Vector3((links ? 1 : -1) * (1.5 + z() * 5), 6 + z() * 5, (z() - 0.6) * 4),
				dreh: new Vector3(z() * 6, z() * 6, z() * 6), achse: new Vector3(z() * 9 - 4.5, z() * 9 - 4.5, z() * 9 - 4.5),
			});
			this.konfetti.setColorAt(i, farben[i % farben.length]!);
		}
		const punkte = new BufferGeometry(), orte = new Float32Array(180 * 3);
		punkte.setAttribute("position", new BufferAttribute(orte, 3));
		this.funken = new Points(punkte, new PointsMaterial({ color: 0xffe08a, size: 0.09, transparent: true, blending: AdditiveBlending, depthWrite: false }));
		this.funken.frustumCulled = false;
		this.konfetti.visible = this.funken.visible = false;
		this.szene.add(this.konfetti, this.funken);
		this.bild = requestAnimationFrame((t) => { this.beginn = this.vorher = t; this.schritt(t); });
	}

	/** Maschennetz: Rückwand, Dach und Seiten als Linien; die Rückwand gibt beim Einschlag nach. */
	private netzBauen(): LineSegments {
		const p: number[] = [], m = 0.2;
		const strecke = (a: [number, number, number], b: [number, number, number]) => {
			const n = Math.max(1, Math.round(Math.hypot(b[0] - a[0], b[1] - a[1], b[2] - a[2]) / m));
			for (let i = 0; i < n; i++) for (const t of [i / n, (i + 1) / n]) p.push(a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t);
		};
		const r = BREITE / 2;
		for (let x = -r; x <= r + 0.01; x += m) { strecke([x, 0, -TIEFE], [x, HOEHE, -TIEFE]); strecke([x, HOEHE, -TIEFE], [x, HOEHE, 0]); }
		for (let y = 0; y <= HOEHE + 0.01; y += m) { strecke([-r, y, -TIEFE], [r, y, -TIEFE]); for (const x of [-r, r]) strecke([x, y, -TIEFE], [x, y, 0]); }
		for (let z = -TIEFE; z <= 0.01; z += m) { strecke([-r, HOEHE, z], [r, HOEHE, z]); for (const x of [-r, r]) strecke([x, 0, z], [x, HOEHE, z]); }
		const g = new BufferGeometry();
		g.setAttribute("position", new BufferAttribute(new Float32Array(p), 3));
		return new LineSegments(g, new LineBasicMaterial({ color: 0xe8fff2, transparent: true, opacity: 0.55 }));
	}

	private schritt(jetzt: number): void {
		const t = (jetzt - this.beginn) / 1000, dt = Math.min(0.05, (jetzt - this.vorher) / 1000);
		this.vorher = jetzt;
		const { clientWidth: b, clientHeight: h } = this.flaeche;
		if (b > 0 && h > 0 && (this.flaeche.width !== Math.floor(b * this.zeichner.getPixelRatio()) || this.kamera.aspect !== b / h)) { this.zeichner.setSize(b, h, false); this.kamera.aspect = b / h; this.kamera.updateProjectionMatrix(); }

		// Schuss in einer Kurve, dann fällt der Ball aus dem Netz
		const s = Math.min(1, t / EINSCHLAG), z = this.treffer;
		if (t < EINSCHLAG) this.ball.position.set(-2.6 + (z.x + 2.6) * s + Math.sin(s * Math.PI) * 0.9, 0.35 + (z.y - 0.35) * s + Math.sin(s * Math.PI) * 0.5, 6.5 + (z.z - 6.5) * s);
		else {
			const n = t - EINSCHLAG, fall = Math.max(0, n - 0.35), y = z.y - 4.9 * fall * fall;
			this.ball.position.set(z.x, y > 0.34 ? y : 0.34 + Math.abs(Math.sin((fall - 0.54) * 7)) * 0.5 * Math.exp(-(fall - 0.54) * 3), z.z - Math.sin(Math.min(1, n / 0.35) * Math.PI) * 0.75 + Math.min(1, fall) * 0.7);
		}
		this.ball.rotation.x -= dt * (t < EINSCHLAG ? 16 : 3 * Math.exp(-(t - EINSCHLAG)));
		this.ball.rotation.y += dt * 2;

		const beule = t < EINSCHLAG ? 0 : Math.cos((t - EINSCHLAG) * 9) * Math.exp(-(t - EINSCHLAG) * 1.9) * -1 + 0;
		const orte = this.netz.geometry.getAttribute("position") as BufferAttribute, r = this.ruhelage;
		for (let i = 0; i < orte.count; i++) {
			const x = r[i * 3]!, y = r[i * 3 + 1]!, tiefe = r[i * 3 + 2]!;
			if (tiefe < -TIEFE + 0.01) { const d2 = (x - z.x) ** 2 + (y - z.y) ** 2; orte.setZ(i, tiefe + beule * 0.9 * Math.exp(-d2 / 0.9)); }
		}
		orte.needsUpdate = true;

		if (t >= EINSCHLAG) {
			const hilf = new Object3D(), fp = this.funken.geometry.getAttribute("position") as BufferAttribute, n = t - EINSCHLAG;
			this.konfetti.visible = this.funken.visible = true;
			this.schnipsel.forEach((k, i) => {
				k.weg.y -= 6.5 * dt;
				k.weg.multiplyScalar(1 - 1.3 * dt);
				if (k.ort.y > 0.03) { k.ort.addScaledVector(k.weg, dt); k.ort.x += Math.sin(t * 4 + i) * dt * 0.5; k.dreh.addScaledVector(k.achse, dt); }
				hilf.position.copy(k.ort);
				hilf.rotation.set(k.dreh.x, k.dreh.y, k.dreh.z);
				hilf.updateMatrix();
				this.konfetti.setMatrixAt(i, hilf.matrix);
			});
			this.konfetti.instanceMatrix.needsUpdate = true;
			for (let i = 0; i < fp.count; i++) { const w = i * 2.399, v = 1 + (i % 17) / 6; fp.setXYZ(i, z.x + Math.cos(w) * v * n, z.y + Math.sin(w) * v * n - 2 * n * n, z.z + 0.3 + (i % 5) * 0.2 * n); }
			fp.needsUpdate = true;
			(this.funken.material as PointsMaterial).opacity = Math.max(0, 1 - n * 1.1);
		}

		// Kamera folgt dem Ball und fährt dann langsam näher; kein Wackeln, kein Blitzen
		const nah = Math.min(1, t / 6);
		this.kamera.position.set(-1.6 + nah * 1.4, 1.75 + nah * 0.2, 8.4 - nah * 1.7);
		this.kamera.lookAt(0.2, 0.75, -0.5);
		this.zeichner.render(this.szene, this.kamera);
		this.bild = requestAnimationFrame((x) => this.schritt(x));
	}

	schliessen(): void {
		cancelAnimationFrame(this.bild);
		this.szene.traverse((o) => {
			const m = o as Mesh;
			m.geometry?.dispose();
			for (const s of [m.material].flat()) { if (!s) continue; (s as MeshStandardMaterial).map?.dispose(); s.dispose(); }
		});
		this.zeichner.dispose();
		this.zeichner.forceContextLoss();
	}
}
