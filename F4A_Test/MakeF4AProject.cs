using System;
using FamiStudio;
class P {
  static int Main(string[] a) {
    // a: out.fms  extraExpansionMask(int, 0=none)
    Init.InitializeBaseSystems(true);
    var p = new Project();
    int extra = a.Length>1 ? int.Parse(a[1]) : 0;
    p.SetExpansionAudioMask(ExpansionType.F4AMask | extra);
    var song = p.CreateSong("s");
    // 0.5s sine 440Hz @ 22050 plus ramp
    var d = new short[11025];
    for (int i=0;i<d.Length;i++) d[i]=(short)(12000*Math.Sin(2*Math.PI*440*i/22050.0));
    var smp = p.CreateDPCMSampleFromWavData("sine", d, 22050, "sine.wav");
    var inst = p.CreateInstrument(ExpansionType.F4A, "f4a");
    inst.MapF4ASample(Note.MusicalNoteC4, smp);
    var ch = song.GetChannelByType(ChannelType.F4A);
    var pat = ch.CreatePatternAndInstance(0, "p");
    var n = pat.GetOrCreateNoteAt(0); n.Value=Note.MusicalNoteC4; n.Instrument=inst; n.Duration=20;
    var n2 = pat.GetOrCreateNoteAt(30); n2.Value=Note.MusicalNoteC4; n2.Instrument=inst; n2.Duration=20;
    if (a.Length>2) { var sq = song.GetChannelByType(ChannelType.Square1).CreatePatternAndInstance(0,"q");
    var sn = sq.GetOrCreateNoteAt(0); sn.Value=Note.MusicalNoteC4; sn.Duration=40; sn.Instrument=p.CreateInstrument(ExpansionType.None,"sq"); }
    var n3 = pat.GetOrCreateNoteAt(60); n3.Value=Note.NoteStop;
    Console.WriteLine("before save: mappings=" + inst.F4AMappings.Count + " samples=" + p.Samples.Count);
    new ProjectFile().Save(p, a[0]);
    var q = new ProjectFile().Load(a[0]);
    foreach (var i in q.Instruments) Console.WriteLine("loaded inst " + i.Name + " f4a=" + i.IsF4A + " maps=" + (i.F4AMappings?.Count));
    Console.WriteLine("loaded samples=" + q.Samples.Count + " mask=" + q.ExpansionAudioMask);
    var L = F4AExport.BuildLayout(q);
    { var w = new System.IO.BinaryWriter(System.IO.File.Create("sine.wav")); int nb=d.Length*2; w.Write(new[]{'R','I','F','F'}); w.Write(36+nb); w.Write(new[]{'W','A','V','E','f','m','t',' '}); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(22050); w.Write(44100); w.Write((short)2); w.Write((short)16); w.Write(new[]{'d','a','t','a'}); w.Write(nb); foreach (var v in d) w.Write(v); w.Close(); System.IO.File.WriteAllBytes("cs_data.bin", L.Data); }
    Console.WriteLine("layout " + (L==null? "null" : L.Samples.Count + " samples, data " + L.Data.Length));
    return 0;
  }
}
