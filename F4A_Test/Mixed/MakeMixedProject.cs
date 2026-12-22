using System;
using FamiStudio;
class M {
  static short[] Sine(double f,int rate,int n){var d=new short[n];for(int i=0;i<n;i++)d[i]=(short)(12000*Math.Sin(2*Math.PI*f*i/rate));return d;}
  static int Main(string[] a) {
    Init.InitializeBaseSystems(true);
    var p = new Project();
    p.SetExpansionAudioMask(ExpansionType.F4AMask | ExpansionType.Vrc6Mask);
    var s1 = p.CreateSong("a"); var s2 = p.CreateSong("b");
    var dmc = new byte[1000]; for (int i=0;i<dmc.Length;i++) dmc[i]=0xAA;
    var ds = p.CreateDPCMSampleFromDmcData("dmc", dmc);
    var fa = p.CreateDPCMSampleFromWavData("sine440", Sine(440,22050,11025), 22050, "a.wav");
    var fb = p.CreateDPCMSampleFromWavData("sine880", Sine(880,44100,22050), 44100, "b.wav");
    var big = p.CreateDPCMSampleFromWavData("big", Sine(300,22050,22050*9), 22050, "big.wav"); // ~9s
    var di = p.CreateInstrument(ExpansionType.None, "dpcm");
    di.MapDPCMSample(Note.MusicalNoteC4, ds);
    var fi = p.CreateInstrument(ExpansionType.F4A, "f4a");
    fi.MapF4ASample(Note.MusicalNoteC4, fa);
    fi.MapF4ASample(Note.MusicalNoteC4+1, fb, 0, 128);
    fi.MapF4ASample(Note.MusicalNoteC4+2, big);
    foreach (var (s,notes) in new[]{(s1,new[]{(0,0,true),(30,0,false),(60,2,false)}),(s2,new[]{(0,1,false),(40,0,false)})}) {
      var dch = s.GetChannelByType(ChannelType.Dpcm); var fch = s.GetChannelByType(ChannelType.F4A);
      var dp = dch.CreatePatternAndInstance(0,"d"); var fp = fch.CreatePatternAndInstance(0,"f");
      foreach (var (t,k,dpcm) in notes) {
        if (dpcm) { var n=dp.GetOrCreateNoteAt(t); n.Value=Note.MusicalNoteC4; n.Instrument=di; n.Duration=10; }
        else { var n=fp.GetOrCreateNoteAt(t); n.Value=(byte)(Note.MusicalNoteC4+k); n.Instrument=fi; n.Duration=20; }
      }
    }
    new ProjectFile().Save(p, a[0]);
    return 0;
  }
}
