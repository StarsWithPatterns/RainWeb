"""Bundle loose text files into one blob the browser harness can fetch. Usage: pack.py <folder> <out>"""
import os, struct, sys
root, out = sys.argv[1:3]; files = []
for d, _, fs in os.walk(root): files += [os.path.join(d, f) for f in fs]
with open(out, "wb") as o:
    o.write(struct.pack("<i", len(files)))
    for f in sorted(files):
        n = os.path.relpath(f, root).replace("\\", "/").encode(); b = open(f, "rb").read()
        o.write(struct.pack("<i", len(n)) + n + struct.pack("<i", len(b)) + b)
print(len(files), "files")
