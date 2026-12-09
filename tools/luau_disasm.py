#!/usr/bin/env python3
"""Minimal Luau 0.685 binary chunk disassembler (verification aid).

Prints every prototype's raw instruction words with the operands the Luau VM will decode, in the
compiler's own encoding (CALL/RETURN use count+1, SETLIST C = count+1, ...). This is the reference
the Ironbrew lifter is checked against.
"""
import sys, struct

OPS = """NOP BREAK LOADNIL LOADB LOADN LOADK MOVE GETGLOBAL SETGLOBAL GETUPVAL SETUPVAL CLOSEUPVALS
GETIMPORT GETTABLE SETTABLE GETTABLEKS SETTABLEKS GETTABLEN SETTABLEN NEWCLOSURE NAMECALL CALL RETURN
JUMP JUMPBACK JUMPIF JUMPIFNOT JUMPIFEQ JUMPIFLE JUMPIFLT JUMPIFNOTEQ JUMPIFNOTLE JUMPIFNOTLT
ADD SUB MUL DIV MOD POW ADDK SUBK MULK DIVK MODK POWK AND OR ANDK ORK CONCAT NOT MINUS LENGTH
NEWTABLE DUPTABLE SETLIST FORNPREP FORNLOOP FORGLOOP FORGPREP_INEXT FASTCALL3 FORGPREP_NEXT NATIVECALL
GETVARARGS DUPCLOSURE PREPVARARGS LOADKX JUMPX FASTCALL COVERAGE CAPTURE SUBRK DIVRK FASTCALL1
FASTCALL2 FASTCALL2K FORGPREP JUMPXEQKNIL JUMPXEQKB JUMPXEQKN JUMPXEQKS IDIV IDIVK""".split()

ABC = {"GETGLOBAL","SETGLOBAL","GETTABLEKS","SETTABLEKS","NAMECALL","SETLIST","JUMPIFEQ","JUMPIFLE",
       "JUMPIFLT","JUMPIFNOTEQ","JUMPIFNOTLE","JUMPIFNOTLT"}
AD = {"LOADB","JUMP","JUMPBACK","JUMPIF","JUMPIFNOT","LOADN","LOADK","GETIMPORT","NEWCLOSURE","DUPTABLE",
      "FORNPREP","FORNLOOP","FORGLOOP","FORGPREP_INEXT","FORGPREP_NEXT","FORGPREP","JUMPXEQKNIL",
      "JUMPXEQKB","JUMPXEQKN","JUMPXEQKS","DUPCLOSURE","LOADKX","FASTCALL","FASTCALL1","FASTCALL2","FASTCALL2K","FASTCALL3"}
AUX = {"GETGLOBAL","SETGLOBAL","GETIMPORT","GETTABLEKS","SETTABLEKS","NAMECALL","SETLIST","NEWTABLE",
       "JUMPIFEQ","JUMPIFLE","JUMPIFLT","JUMPIFNOTEQ","JUMPIFNOTLE","JUMPIFNOTLT","JUMPXEQKN","JUMPXEQKS",
       "JUMPXEQKNIL","JUMPXEQKB","FORGLOOP","LOADKX","FASTCALL2","FASTCALL2K","FASTCALL3"}


class Buf:
    def __init__(self, data):
        self.d = data
        self.i = 0
    def byte(self):
        v = self.d[self.i]; self.i += 1; return v
    def varint(self):
        r = 0; s = 0
        while True:
            b = self.byte()
            r |= (b & 127) << s
            s += 7
            if not b & 128:
                return r
    def bytes(self):
        return self.d[self.i:self.i + self.varint()] if False else None
    def string(self):
        n = self.varint()
        s = self.d[self.i:self.i + n]
        self.i += n
        return s
    def u32(self):
        v = struct.unpack_from('<I', self.d, self.i)[0]; self.i += 4; return v


def main(path):
    data = open(path, 'rb').read()
    b = Buf(data)
    version = b.byte()
    types = b.byte() if version >= 4 else 0
    strings = [b.string() for _ in range(b.varint())]
    if types == 3:
        idx = b.byte()
        while idx != 0:
            b.varint(); idx = b.byte()
    n = b.varint()
    for p in range(n):
        maxstack = b.byte(); nparams = b.byte(); nupvals = b.byte(); isvararg = b.byte()
        flags = b.byte() if version >= 4 else 0
        tsize = b.varint() if version >= 4 else 0
        if tsize:
            b.i += tsize
        isize = b.varint()
        words = [b.u32() for _ in range(isize)]
        nconst = b.varint()
        for _ in range(nconst):
            t = b.byte()
            if t == 0: pass
            elif t == 1: b.byte()
            elif t == 2: b.i += 8
            elif t == 3: b.string()
            elif t == 4: b.i += 4
            elif t == 5:
                for _ in range(b.varint()): b.varint()
            elif t == 6: b.varint()
            elif t == 7: b.i += 4 * 4
            else: raise SystemExit(f"constant type {t}")
        for _ in range(b.varint()): b.varint()
        linedefined = b.varint()
        name = b.varint()
        if b.byte():
            gap = b.byte()
            intervals = ((isize - 1) >> gap) + 1
            b.i += isize
            b.i += intervals * 4
        if b.byte():
            for _ in range(b.varint()):
                b.varint(); b.varint(); b.varint(); b.byte()
            for _ in range(b.varint()): b.varint()
        nm = strings[name - 1].decode('latin-1') if name else '?'
        print(f"== proto {p} name={nm!r} params={nparams} upvals={nupvals} vararg={isvararg}")
        j = 0
        while j < isize:
            w = words[j]
            op = w & 0xff
            opname = OPS[op] if op < len(OPS) else f"?{op}"
            A = (w >> 8) & 0xff; B = (w >> 16) & 0xff; C = (w >> 24) & 0xff
            D = struct.unpack('<i', struct.pack('<I', w))[0] >> 16
            aux = words[j + 1] if opname in AUX and j + 1 < isize else None
            extra = f" AUX={aux}" if aux is not None else ""
            print(f"  [{j:3}] {opname:16} A={A:3} B={B:3} C={C:3} D={D:6}{extra}")
            j += 2 if (opname in AUX) else 1


if __name__ == '__main__':
    main(sys.argv[1])
