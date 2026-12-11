using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

// Reads a TrackMania Nations Forever replay (.Replay.Gbx): who drove it, on which map,
// the time, the checkpoint times, and where the car was every 0.1 seconds.
//
// Written from the file layout, checked against one real replay (A01-Race):
//   "GBX", version 6, "BUCR", class id, the header chunks, two node counts,
//   then the body, LZO-compressed.
//   Header chunk 0x03093000: map uid, environment, author, time (ms), driver's
//     nickname and login.
//   Body chunk 0x03093002: the map itself, a whole .Gbx; its header chunk
//     0x03043003 has the map's name.
//   Body chunk 0x0303F005: the ghost's samples, zlib-compressed: a short header
//     (sample period in ms), then one record per sample that starts with the
//     car's position as three floats (x, y, z).
//   Body chunk 0x0309200B: the checkpoint times (ms); the last one is the finish.
public class GbxReplay
{
	public string mapName = "", mapUid = "", player = "", login = "";
	public int timeMs;
	public List<int> checkpointMs = new List<int>();
	public int samplePeriodMs;
	public List<float[]> positions = new List<float[]>();   // x, y, z every samplePeriodMs from race time 0

	public static GbxReplay Read(string path)
	{
		byte[] file = File.ReadAllBytes(path);
		if(file.Length < 9 || Encoding.ASCII.GetString(file, 0, 3) != "GBX")
			throw new InvalidDataException("not a .Gbx file");
		int version = BitConverter.ToUInt16(file, 3);
		if(version != 6 || (char)file[7] != 'C')
			throw new InvalidDataException("expected a version 6 .Gbx with a compressed body (TMNF), got version " + version);

		GbxReplay r = new GbxReplay();
		int userDataSize = BitConverter.ToInt32(file, 9 + 4);
		ReadHeaderChunks(file, 9 + 4 + 4, userDataSize, r);
		byte[] body = Body(file, 0);

		ReadMapName(body, r);
		ReadSamples(body, r);
		ReadCheckpoints(body, r);
		if(r.positions.Count == 0) throw new InvalidDataException("no ghost samples found");
		return r;
	}

	// The decompressed body of the version 6 .Gbx that starts at `start` in `file`: past
	// the class id, the header chunks and the node counts.
	public static byte[] Body(byte[] file, int start)
	{
		if(Encoding.ASCII.GetString(file, start, 3) != "GBX" || BitConverter.ToUInt16(file, start + 3) != 6 || (char)file[start + 7] != 'C')
			throw new InvalidDataException("expected a version 6 .Gbx with a compressed body (TMNF)");
		int o = start + 9 + 4;   // past the class id
		int userDataSize = BitConverter.ToInt32(file, o); o += 4 + userDataSize;
		o += 4;                  // the node count
		if(BitConverter.ToInt32(file, o) != 0) throw new InvalidDataException("the .Gbx refers to other files, which isn't read here");
		o += 4;
		int bodySize = BitConverter.ToInt32(file, o); o += 4;
		int packedSize = BitConverter.ToInt32(file, o); o += 4;
		return Lzo.Decompress(file, o, packedSize, bodySize);
	}

	// The driver's name without TrackMania's $-formatting codes (colors, italics).
	public static string Plain(string formatted)
	{
		string s = formatted.Replace("﻿", "").Replace("$$", "\u0001");
		s = Regex.Replace(s, @"\$([0-9a-fA-F]{3}|[lh]\[[^\]]*\]|.)", "");
		return s.Replace("\u0001", "$").Trim();
	}

	static void ReadHeaderChunks(byte[] file, int start, int size, GbxReplay r)
	{
		int count = BitConverter.ToInt32(file, start);
		int table = start + 4, data = table + 8 * count;
		for(int i = 0; i < count; i++)
		{
			uint id = BitConverter.ToUInt32(file, table + 8 * i);
			int chunkSize = BitConverter.ToInt32(file, table + 8 * i + 4) & 0x7FFFFFFF;
			if(id == 0x03093000)
			{
				Reader rd = new Reader(file, data);
				int v = rd.Int();
				if(v >= 2)
				{
					r.mapUid = rd.LookbackString();
					rd.LookbackString();   // environment
					rd.LookbackString();   // map author
					r.timeMs = rd.Int();
					r.player = rd.String();
					if(v >= 6) r.login = rd.String();
				}
			}
			data += chunkSize;
		}
	}

	static void ReadMapName(byte[] body, GbxReplay r)
	{
		if(BitConverter.ToUInt32(body, 0) != 0x03093002) return;
		int mapStart = 8;   // chunk id, then the map's size
		if(Encoding.ASCII.GetString(body, mapStart, 3) != "GBX") return;
		int o = mapStart + 9 + 4;
		int userDataSize = BitConverter.ToInt32(body, o); o += 4;
		int count = BitConverter.ToInt32(body, o);
		int table = o + 4, data = table + 8 * count;
		for(int i = 0; i < count; i++)
		{
			uint id = BitConverter.ToUInt32(body, table + 8 * i);
			int chunkSize = BitConverter.ToInt32(body, table + 8 * i + 4) & 0x7FFFFFFF;
			if(id == 0x03043003)
			{
				Reader rd = new Reader(body, data);
				rd.Byte();   // chunk version
				rd.LookbackString();   // uid
				rd.LookbackString();   // environment
				rd.LookbackString();   // author
				r.mapName = rd.String();
				return;
			}
			data += chunkSize;
		}
	}

	static void ReadSamples(byte[] body, GbxReplay r)
	{
		int at = Find(body, 0x0303F005, 0);
		if(at < 0) throw new InvalidDataException("no ghost in this replay");
		int unpacked = BitConverter.ToInt32(body, at + 4);
		int packed = BitConverter.ToInt32(body, at + 8);
		byte[] g = new byte[unpacked];
		// skip the 2-byte zlib header; DeflateStream reads the raw stream
		using(DeflateStream z = new DeflateStream(new MemoryStream(body, at + 14, packed - 2), CompressionMode.Decompress))
		{
			int got = 0, n;
			while(got < unpacked && (n = z.Read(g, got, unpacked - got)) > 0) got += n;
		}
		Reader rd = new Reader(g, 0);
		rd.Int();   // class id of the recorded object (the car)
		rd.Int();   // skip flag
		rd.Int();   // unknown
		r.samplePeriodMs = rd.Int();
		rd.Int();   // version
		int bufferSize = rd.Int();
		int buffer = rd.pos;
		rd.pos += bufferSize;
		int samples = rd.Int();
		if(samples == 0) return;
		int first = rd.Int();
		List<int> offsets = new List<int>();
		if(samples == 1)
		{
			offsets.Add(first);
		}
		else
		{
			int size = rd.Int();
			if(size == -1)
			{
				int sizes = rd.Int();
				int off = first;
				for(int i = 0; i < sizes; i++) { offsets.Add(off); off += rd.Int(); }
			}
			else
			{
				for(int i = 0; i < samples; i++) offsets.Add(first + i * size);
			}
		}
		foreach(int off in offsets)
		{
			int p = buffer + off;
			r.positions.Add(new[] { BitConverter.ToSingle(g, p), BitConverter.ToSingle(g, p + 4), BitConverter.ToSingle(g, p + 8) });
		}
	}

	static void ReadCheckpoints(byte[] body, GbxReplay r)
	{
		int at = Find(body, 0x0309200B, 0);
		if(at < 0) return;
		int o = at + 4;
		if(Encoding.ASCII.GetString(body, o, 4) == "PIKS") o += 8;   // a skippable chunk: "PIKS" and its size
		int count = BitConverter.ToInt32(body, o); o += 4;
		for(int i = 0; i < count; i++) r.checkpointMs.Add(BitConverter.ToInt32(body, o + 8 * i));
	}

	static int Find(byte[] data, uint id, int from)
	{
		for(int i = from; i + 4 <= data.Length; i++)
			if(BitConverter.ToUInt32(data, i) == id) return i;
		return -1;
	}

	class Reader
	{
		readonly byte[] d;
		public int pos;
		bool lookbackStarted;
		public Reader(byte[] d, int pos) { this.d = d; this.pos = pos; }
		public byte Byte() { return d[pos++]; }
		public int Int() { int v = BitConverter.ToInt32(d, pos); pos += 4; return v; }
		public string String() { int n = Int(); string s = Encoding.UTF8.GetString(d, pos, n); pos += n; return s; }

		// A string that is written once and referred to by number afterwards. Only
		// new strings are needed here; references and built-in ids come back empty.
		public string LookbackString()
		{
			if(!lookbackStarted) { Int(); lookbackStarted = true; }   // the lookback version
			uint index = (uint)Int();
			if(index == 0xFFFFFFFF) return "";
			if((index & 0xC0000000) != 0 && (index & 0x3FFFFFFF) == 0) return String();
			return "";
		}
	}
}

// LZO1X decompression (the compression the .Gbx body uses), written from the format
// description: a stream of literal runs and back-references to earlier output.
public static class Lzo
{
	public static byte[] Decompress(byte[] src, int start, int length, int outLength)
	{
		byte[] o = new byte[outLength];
		int ip = start, op = 0, t;
		int end = start + length;

		Action<int> literal = n => { Array.Copy(src, ip, o, op, n); ip += n; op += n; };
		Action<int, int> copy = (dist, n) =>
		{
			int p = op - dist;
			if(p < 0) throw new InvalidDataException("bad LZO back-reference");
			for(int k = 0; k < n; k++) o[op++] = o[p + k];
		};
		Func<int, int, int> extend = (b, small) =>
		{
			if(small != 0) return small;
			int v = 0;
			while(src[ip] == 0) { v += 255; ip++; }
			return v + b + src[ip++];
		};

		// The states of the format: after a literal run, after the first literal run,
		// reading a match, and after a match (which may carry up to 3 literals).
		int state;
		t = 0;
		if(src[ip] > 17)
		{
			t = src[ip++] - 17;
			literal(t);
			if(t < 4) { t = src[ip++]; state = 2; } else state = 1;
		}
		else state = 0;

		while(true)
		{
			if(state == 0)
			{
				t = src[ip++];
				if(t >= 16) { state = 2; continue; }
				literal(extend(15, t) + 3);
				state = 1;
			}
			if(state == 1)
			{
				t = src[ip++];
				if(t >= 16) { state = 2; continue; }
				int dist = 1 + 0x800 + (t >> 2) + (src[ip++] << 2);
				copy(dist, 3);
				state = 3;
			}
			if(state == 2)
			{
				if(t >= 64)
				{
					int dist = 1 + ((t >> 2) & 7) + (src[ip++] << 3);
					copy(dist, (t >> 5) + 1);
				}
				else if(t >= 32)
				{
					int n = extend(31, t & 31);
					int dist = 1 + (src[ip] >> 2) + (src[ip + 1] << 6); ip += 2;
					copy(dist, n + 2);
				}
				else if(t >= 16)
				{
					int hi = (t & 8) << 11;
					int n = extend(7, t & 7);
					int d = hi + (src[ip] >> 2) + (src[ip + 1] << 6); ip += 2;
					if(d == 0) break;   // end of stream
					copy(d + 0x4000, n + 2);
				}
				else
				{
					int dist = 1 + (t >> 2) + (src[ip++] << 2);
					copy(dist, 2);
				}
				state = 3;
			}
			if(state == 3)
			{
				t = src[ip - 2] & 3;
				if(t == 0) { state = 0; continue; }
				literal(t);
				t = src[ip++];
				state = 2;
			}
			if(ip > end) throw new InvalidDataException("LZO data ran past its end");
		}
		if(op != outLength) throw new InvalidDataException("LZO gave " + op + " bytes, expected " + outLength);
		return o;
	}
}
