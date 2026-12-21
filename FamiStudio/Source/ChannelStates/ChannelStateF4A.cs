namespace FamiStudio
{
    // F4A has no emulation in the app yet (the goal is NSFP export). This channel is silent when playing in the app.
    public class ChannelStateF4A : ChannelState
    {
        public ChannelStateF4A(IPlayerInterface player, int apuIdx, int channelIdx, int tuning, bool pal) : base(player, apuIdx, channelIdx, tuning, pal)
        {
        }

        public override void UpdateAPU()
        {
        }
    }
}
