"""Draws the Einzel icon and logo in VectorCraft and writes every file made from them.

    python -I art/make.py            (from the repository root)

VectorCraft's command-line tool draws each one from the steps below (VECTORCRAFT_CLI names it
if it is not at the default path). Written to art/: the .vectorcraft sources, which open in
VectorCraft for editing, and SVGs with the text as outlines. Written to src/Einzel.Shell/Assets/:
einzel.ico (16, 24 and 32 pixels from the simplified icon, 48 to 256 from the full one) and
einzel-256.png. The icon is an einzel lens: three tubes, the middle one at high voltage, and a
beam focused through a crossover. The simplified icon keeps three thick rays and drops the
field lines, which are haze at 16 pixels.
"""
import json, os, struct, subprocess, sys, tempfile

def icon(steps, ox=0, oy=0, name=None, small=False):
    def c(cmd,**p): steps.append({"command":cmd,"params":p}); return len(steps)-1
    X=lambda x: x+ox; Y=lambda y: y+oy
    bg=c("shape.rectangle",x=X(16),y=Y(16),width=480,height=480,radius=104)
    c("paint.setFill",id=f"${bg}.id",gradient={"kind":"linear","angle":-90,"stops":[{"offset":0,"color":"#16294a"},{"offset":1,"color":"#0a1424"}]})
    c("paint.setStroke",id=f"${bg}.id",color="#2c4a72")
    c("stroke.set",id=f"${bg}.id",weight=(10 if small else 4),align="inside")
    # equipotentials in the two gaps, bowed away from the centre electrode
    for gx,d in (() if small else ((177,-1),(335,1))):
        for k,(bow,op) in enumerate(((26,30),(48,18))):
            p=c("path.create",anchors=[{"x":X(gx),"y":Y(166),"out":[X(gx+d*bow),Y(222)]},{"x":X(gx),"y":Y(346),"in":[X(gx+d*bow),Y(290)]}],closed=False)
            c("paint.setFill",id=f"${p}.id",none=True)
            c("paint.setStroke",id=f"${p}.id",color="#8fd9ff",opacity=op)
            c("stroke.set",id=f"${p}.id",weight=3,cap="round")
    slate="#8ea3ba"; orange="#f4a63c"
    for y in (104,352):
        for (x,w,col) in ((56,104,slate),(196,120,orange),(352,104,slate)):
            r=c("shape.rectangle",x=X(x),y=Y(y),width=w,height=56,radius=14)
            c("paint.setFill",id=f"${r}.id",color=col); c("paint.setStroke",id=f"${r}.id",none=True)
    def ray(h):
        A=(40,256+h); B=(300,256+0.55*h); s=-0.55*h/88.0
        Cx=470; Cy=B[1]+s*(Cx-B[0])
        return [{"x":X(A[0]),"y":Y(A[1]),"out":[X(185),Y(256+h)]},
                {"x":X(B[0]),"y":Y(B[1]),"in":[X(B[0]-65),Y(B[1]-s*65)],"out":[X(B[0]+40),Y(B[1]+s*40)]},
                {"x":X(Cx),"y":Y(Cy),"in":[X(Cx-40),Y(Cy-s*40)]}]
    keys=[]
    for h in ((-72,72) if small else (-70,70)):
        r=c("path.create",anchors=ray(h),closed=False); keys.append(r)
        c("paint.setFill",id=f"${r}.id",none=True)
        c("paint.setStroke",id=f"${r}.id",gradient={"kind":"linear","angle":0,"stops":[{"offset":0,"color":("#5fd0f6" if small else "#3fb6e8")},{"offset":0.75,"color":"#8ee9ff"},{"offset":1,"color":"#d9fbff"}]})
        c("stroke.set",id=f"${r}.id",weight=(36 if small else 6.5),cap="round")
    c("object.blend.make",ids=[f"${k}.id" for k in keys],spacing="steps",value=(1 if small else 5))
    if small: return
    g=c("shape.ellipse",x=X(358),y=Y(226),width=60,height=60)
    c("paint.setFill",id=f"${g}.id",gradient={"kind":"radial","stops":[{"offset":0,"color":"#ffffff","opacity":0.95},{"offset":0.3,"color":"#b5f5ff","opacity":0.6},{"offset":1,"color":"#63d8f6","opacity":0}]})
    c("paint.setStroke",id=f"${g}.id",none=True)

def logo(variant, ink, sub):
    steps=[{"command":"file.new","params":{"width":1420,"height":512,"units":"Pixels","colorMode":"rgb","name":f"einzel-logo-{variant}"}}]
    icon(steps)
    steps.append({"command":"text.create","params":{"x":572,"y":318,"text":"einzel","size":280,"font":"Inter","style":"SemiBold","color":ink}})
    steps.append({"command":"text.create","params":{"x":584,"y":420,"text":"open ion optics","size":72,"font":"Inter","style":"Regular","color":sub}})
    return steps

def main():
    cli = os.environ.get("VECTORCRAFT_CLI", r"C:\Program Files\ArtCraft\VectorCraft\vectorcraft-cli.exe")
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    art = os.path.join(root, "art"); assets = os.path.join(root, "src", "Einzel.Shell", "Assets")
    def run(*args): subprocess.run([cli, *args], check=True, stdout=subprocess.DEVNULL)
    docs = {}
    for small in (False, True):
        name = "einzel-icon-small" if small else "einzel-icon"
        steps=[{"command":"file.new","params":{"width":512,"height":512,"units":"Pixels","colorMode":"rgb","name":name}}]
        icon(steps, small=small); docs[name] = steps
    docs["einzel-logo-light"] = logo("light", "#0f1b2d", "#55657a")
    docs["einzel-logo-dark"] = logo("dark", "#ffffff", "#a9b8ca")
    with tempfile.TemporaryDirectory() as tmp:
        for name, steps in docs.items():
            js = os.path.join(tmp, name + ".json")
            json.dump(steps, open(js, "w"))
            src = os.path.join(art, name + ".vectorcraft")
            run("run", "--commands", js, "--export", src)
            run("convert", src, os.path.join(art, name + ".svg"), "--outline-text")
        pngs = []
        for size in (16, 24, 32, 48, 64, 128, 256):
            png = os.path.join(tmp, f"{size}.png")
            run("convert", os.path.join(art, "einzel-icon-small.vectorcraft" if size <= 32 else "einzel-icon.vectorcraft"), png, "--width", str(size))
            pngs.append((size, open(png, "rb").read()))
        offset = 6 + 16 * len(pngs); entries = b""
        for size, data in pngs:
            entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset); offset += len(data)
        with open(os.path.join(assets, "einzel.ico"), "wb") as f:
            f.write(struct.pack("<HHH", 0, 1, len(pngs)) + entries + b"".join(d for _, d in pngs))
        with open(os.path.join(assets, "einzel-256.png"), "wb") as f:
            f.write(dict(pngs)[256])

if __name__ == "__main__":
    main()
