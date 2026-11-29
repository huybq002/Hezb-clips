using HezbClips.Core.Video;

namespace HezbClips.Core.Tests;

public class VideoEditTests
{
    static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
    static readonly TimeSpan Dur = S(20);
    static (TimeSpan, TimeSpan) C(double a, double b) => (S(a), S(b));
    static VideoEditPlan Plan(params (TimeSpan, TimeSpan)[] cuts) => new() { Cuts = cuts };
    static string Args(VideoEditPlan p, bool audio = true, VideoEncoder enc = VideoEncoder.Libx264) =>
        FfmpegCommandBuilder.EditArgs("in.mp4", "out.mp4", p, Dur, audio, 1280, 720, enc);

    // ---- cuts ----

    [Fact] public void No_cuts_keeps_everything() =>
        Assert.Equal(new[] { C(0, 20) }, new VideoEditPlan().KeptSegments(Dur));

    [Fact] public void Middle_cut_leaves_two_parts() =>
        Assert.Equal(new[] { C(0, 5), C(10, 20) }, Plan(C(5, 10)).KeptSegments(Dur));

    [Fact] public void Cuts_at_start_and_end() =>
        Assert.Equal(new[] { C(3, 17) }, Plan(C(0, 3), C(17, 20)).KeptSegments(Dur));

    [Fact] public void Unsorted_overlapping_and_touching_cuts_are_merged() =>
        Assert.Equal(new[] { C(2, 9), C(12, 14) }, Plan(C(8, 9), C(2, 5), C(4, 7), C(7, 8), C(12, 14)).MergedCuts(Dur));

    [Fact] public void Cut_inside_another_cut_vanishes() =>
        Assert.Equal(new[] { C(2, 10) }, Plan(C(2, 10), C(4, 6)).MergedCuts(Dur));

    [Fact] public void Out_of_range_cuts_are_clamped_and_empty_ones_dropped() =>
        Assert.Equal(new[] { C(0, 4), C(18, 20) }, Plan(C(-5, 4), C(18, 99), C(30, 40), C(7, 7), C(9, 3)).MergedCuts(Dur));

    [Fact] public void Whole_video_cut_keeps_nothing()
    {
        var p = Plan(C(0, 20));
        Assert.Empty(p.KeptSegments(Dur));
        Assert.Equal(TimeSpan.Zero, p.OutputDuration(Dur));
        Assert.Throws<InvalidOperationException>(() => Args(p));
    }

    [Fact] public void Cuts_covering_whole_video_in_pieces_keep_nothing() =>
        Assert.Empty(Plan(C(0, 10), C(10, 25)).KeptSegments(Dur));

    // ---- duration and speed ----

    [Fact] public void Output_duration_is_kept_length() => Assert.Equal(S(15), Plan(C(5, 10)).OutputDuration(Dur));

    [Theory]
    [InlineData(0.5, 40)] [InlineData(0.75, 26.666667)] [InlineData(1, 20)] [InlineData(1.25, 16)]
    [InlineData(1.5, 13.333333)] [InlineData(2, 10)] [InlineData(3, 6.666667)] [InlineData(4, 5)]
    public void Output_duration_divides_by_speed(double speed, double expected) =>
        Assert.Equal(expected, new VideoEditPlan { Speed = speed }.OutputDuration(Dur).TotalSeconds, 4);

    [Fact] public void Cut_and_speed_combine() =>
        Assert.Equal(S(7.5), new VideoEditPlan { Cuts = new[] { C(5, 10) }, Speed = 2 }.OutputDuration(Dur));

    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void Bad_speed_is_rejected(double speed) => Assert.Throws<ArgumentOutOfRangeException>(() => new VideoEditPlan { Speed = speed });

    [Theory]
    [InlineData(0.5, "atempo=0.5")] [InlineData(0.75, "atempo=0.75")] [InlineData(1.5, "atempo=1.5")] [InlineData(2, "atempo=2")]
    [InlineData(3, "atempo=2,atempo=1.5")] [InlineData(4, "atempo=2,atempo=2")] [InlineData(8, "atempo=2,atempo=2,atempo=2")]
    [InlineData(0.25, "atempo=0.5,atempo=0.5")] [InlineData(0.3, "atempo=0.5,atempo=0.6")]
    public void Atempo_chain_stays_within_range(double speed, string expected) => Assert.Equal(expected, FfmpegCommandBuilder.AtempoChain(speed));

    [Fact] public void Every_speed_step_chain_multiplies_back_to_the_speed()
    {
        foreach (var speed in VideoEditPlan.SpeedSteps)
        {
            var stages = FfmpegCommandBuilder.AtempoChain(speed).Split(',').Select(s => double.Parse(s["atempo=".Length..], System.Globalization.CultureInfo.InvariantCulture)).ToList();
            Assert.All(stages, st => Assert.InRange(st, 0.5, 2.0));
            Assert.Equal(speed, stages.Aggregate(1.0, (a, b) => a * b), 3);
        }
    }

    // ---- crop ----

    [Fact] public void Crop_is_made_even_and_kept_inside_the_frame()
    {
        Assert.Equal(new CropRect(100, 50, 400, 300), new CropRect(101, 51, 401, 301).Normalized(1280, 720));
        Assert.Equal(new CropRect(1200, 700, 80, 20), new CropRect(1200, 700, 500, 500).Normalized(1280, 720));
        Assert.Equal(new CropRect(0, 0, 2, 2), new CropRect(-5, -5, 0, 1).Normalized(1280, 720));
        Assert.Equal(new CropRect(1278, 718, 2, 2), new CropRect(5000, 5000, 10, 10).Normalized(1280, 720));
    }

    [Fact] public void Crop_covering_the_frame_is_no_crop()
    {
        Assert.Null(new VideoEditPlan { Crop = new CropRect(0, 0, 1280, 720) }.EffectiveCrop(1280, 720));
        Assert.Null(new VideoEditPlan { Crop = new CropRect(0, 0, 9999, 9999) }.EffectiveCrop(1280, 720));
        Assert.NotNull(new VideoEditPlan { Crop = new CropRect(0, 0, 1280, 718) }.EffectiveCrop(1280, 720));
    }

    // ---- no-op ----

    [Fact] public void Plain_plan_is_no_op() => Assert.True(new VideoEditPlan().IsNoOp(Dur, 1280, 720, true));
    [Fact] public void Out_of_range_cut_is_still_no_op() => Assert.True(Plan(C(30, 40)).IsNoOp(Dur, 1280, 720, true));
    [Fact] public void Full_frame_crop_is_no_op() => Assert.True(new VideoEditPlan { Crop = new CropRect(0, 0, 1280, 720) }.IsNoOp(Dur, 1280, 720, true));
    [Fact] public void Mute_is_an_edit_only_when_there_is_sound()
    {
        Assert.False(new VideoEditPlan { Mute = true }.IsNoOp(Dur, 1280, 720, true));
        Assert.True(new VideoEditPlan { Mute = true }.IsNoOp(Dur, 1280, 720, false));
    }
    [Fact] public void Cut_speed_and_crop_are_edits()
    {
        Assert.False(Plan(C(1, 2)).IsNoOp(Dur, 1280, 720, true));
        Assert.False(new VideoEditPlan { Speed = 1.25 }.IsNoOp(Dur, 1280, 720, true));
        Assert.False(new VideoEditPlan { Crop = new CropRect(0, 0, 640, 360) }.IsNoOp(Dur, 1280, 720, true));
    }

    // ---- command strings ----

    const string Tail = "-pix_fmt yuv420p -colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv";

    [Fact] public void Mute_only_copies_the_picture() =>
        Assert.Equal("-y -i \"in.mp4\" -c:v copy -an -movflags +faststart \"out.mp4\"", Args(new VideoEditPlan { Mute = true }));

    [Fact] public void Middle_cut_with_sound() =>
        Assert.Equal("-y -i \"in.mp4\" -filter_complex \"" +
            "[0:v:0]trim=start=0:end=5,setpts=PTS-STARTPTS[v0];[0:a:0]atrim=start=0:end=5,asetpts=PTS-STARTPTS[a0];" +
            "[0:v:0]trim=start=10:end=20,setpts=PTS-STARTPTS[v1];[0:a:0]atrim=start=10:end=20,asetpts=PTS-STARTPTS[a1];" +
            "[v0][a0][v1][a1]concat=n=2:v=1:a=1[cv][ca]\" -map \"[cv]\" -map \"[ca]\" " +
            $"-c:v libx264 -preset veryfast -crf 18 {Tail} -c:a aac -b:a 192k -movflags +faststart \"out.mp4\"", Args(Plan(C(5, 10))));

    [Fact] public void Cut_at_the_start_is_a_single_trim_without_concat() =>
        Assert.Equal("-y -i \"in.mp4\" -filter_complex \"" +
            "[0:v:0]trim=start=3:end=20,setpts=PTS-STARTPTS[v0];[0:a:0]atrim=start=3:end=20,asetpts=PTS-STARTPTS[a0]\" -map \"[v0]\" -map \"[a0]\" " +
            $"-c:v libx264 -preset veryfast -crf 18 {Tail} -c:a aac -b:a 192k -movflags +faststart \"out.mp4\"", Args(Plan(C(0, 3))));

    [Fact] public void Speed_only_changes_picture_and_sound() =>
        Assert.Equal("-y -i \"in.mp4\" -filter_complex \"[0:v:0]setpts=PTS/2[v];[0:a:0]atempo=2[a]\" -map \"[v]\" -map \"[a]\" " +
            $"-c:v libx264 -preset veryfast -crf 18 {Tail} -c:a aac -b:a 192k -movflags +faststart \"out.mp4\"", Args(new VideoEditPlan { Speed = 2 }));

    [Fact] public void Slow_motion_uses_atempo_half() =>
        Assert.Contains("[0:v:0]setpts=PTS/0.5[v];[0:a:0]atempo=0.5[a]", Args(new VideoEditPlan { Speed = 0.5 }));

    [Fact] public void Triple_speed_chains_two_atempo_stages() =>
        Assert.Contains("[0:a:0]atempo=2,atempo=1.5[a]", Args(new VideoEditPlan { Speed = 3 }));

    [Fact] public void Crop_only_keeps_the_sound_track_unfiltered() =>
        Assert.Equal("-y -i \"in.mp4\" -filter_complex \"[0:v:0]crop=640:360:100:50[v]\" -map \"[v]\" -map 0:a:0 " +
            $"-c:v libx264 -preset veryfast -crf 18 {Tail} -c:a aac -b:a 192k -movflags +faststart \"out.mp4\"",
            Args(new VideoEditPlan { Crop = new CropRect(101, 51, 641, 361) }));

    [Fact] public void Mute_with_edits_drops_all_audio_filters()
    {
        var a = Args(new VideoEditPlan { Cuts = new[] { C(5, 10) }, Speed = 2, Mute = true });
        Assert.Equal("-y -i \"in.mp4\" -filter_complex \"" +
            "[0:v:0]trim=start=0:end=5,setpts=PTS-STARTPTS[v0];[0:v:0]trim=start=10:end=20,setpts=PTS-STARTPTS[v1];" +
            "[v0][v1]concat=n=2:v=1:a=0[cv];[cv]setpts=PTS/2[v]\" -map \"[v]\" " +
            $"-c:v libx264 -preset veryfast -crf 18 {Tail} -an -movflags +faststart \"out.mp4\"", a);
    }

    [Fact] public void Clip_without_sound_never_maps_audio() =>
        Assert.DoesNotContain("0:a", Args(new VideoEditPlan { Cuts = new[] { C(5, 10) } }, audio: false));

    [Fact] public void Cut_speed_and_crop_in_one_command() =>
        Assert.Equal("-y -i \"in.mp4\" -filter_complex \"" +
            "[0:v:0]trim=start=0:end=5,setpts=PTS-STARTPTS[v0];[0:a:0]atrim=start=0:end=5,asetpts=PTS-STARTPTS[a0];" +
            "[0:v:0]trim=start=10:end=20,setpts=PTS-STARTPTS[v1];[0:a:0]atrim=start=10:end=20,asetpts=PTS-STARTPTS[a1];" +
            "[v0][a0][v1][a1]concat=n=2:v=1:a=1[cv][ca];" +
            "[cv]crop=640:360:0:0,setpts=PTS/1.5[v];[ca]atempo=1.5[a]\" -map \"[v]\" -map \"[a]\" " +
            $"-c:v h264_nvenc -preset p5 -cq 19 {Tail} -c:a aac -b:a 192k -movflags +faststart \"out.mp4\"",
            Args(new VideoEditPlan { Cuts = new[] { C(5, 10) }, Speed = 1.5, Crop = new CropRect(0, 0, 640, 360) }, enc: VideoEncoder.H264Nvenc));

    [Fact] public void Fractional_cut_times_use_milliseconds() =>
        Assert.Contains("trim=start=0:end=1.234,", Args(Plan((S(1.2344), S(2)))));

    // ---- output file name ----

    [Fact] public void Output_name_never_overwrites()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var input = Path.Combine(dir, "clip.mp4");
            Assert.Equal(Path.Combine(dir, "clip_edit.mp4"), VideoEditService.NextOutputPath(input));
            File.WriteAllText(Path.Combine(dir, "clip_edit.mp4"), "x");
            Assert.Equal(Path.Combine(dir, "clip_edit_1.mp4"), VideoEditService.NextOutputPath(input));
            File.WriteAllText(Path.Combine(dir, "clip_edit_1.mp4"), "x");
            Assert.Equal(Path.Combine(dir, "clip_edit_2.mp4"), VideoEditService.NextOutputPath(input));
        }
        finally { Directory.Delete(dir, true); }
    }
}

// Integration test: needs ffmpeg + ffprobe on PATH or in FFMPEG_DIR; returns early (vacuous pass) otherwise.
public class VideoEditServiceTests
{
    static string? FindOnPath(string exe) =>
        Environment.GetEnvironmentVariable("FFMPEG_DIR") is { } d0 && File.Exists(Path.Combine(d0, exe)) ? Path.Combine(d0, exe) :
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, exe)).FirstOrDefault(File.Exists);

    [Fact] public async Task Cut_and_speed_make_a_new_shorter_file_and_keep_the_original()
    {
        var ffmpeg = FindOnPath("ffmpeg.exe");
        if (ffmpeg is null || FindOnPath("ffprobe.exe") is null) return;
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var inp = Path.Combine(dir, "in.mp4");
            var gen = System.Diagnostics.Process.Start(ffmpeg,
                $"-loglevel error -y -f lavfi -i testsrc2=size=320x240:rate=30 -f lavfi -i sine=frequency=440 -t 6 -pix_fmt yuv420p -c:a aac \"{inp}\"")!;
            await gen.WaitForExitAsync();
            var size = new FileInfo(inp).Length;
            var svc = new VideoEditService(ffmpeg);
            var info = await svc.ProbeAsync(inp, default);
            Assert.True(info.HasAudio);
            Assert.Equal((320, 240), (info.Width, info.Height));
            var plan = new VideoEditPlan { Cuts = new[] { (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)) }, Speed = 2 };
            var outp = await svc.RunAsync(inp, plan, info, new Progress<double>(), default);
            Assert.Equal(Path.Combine(dir, "in_edit.mp4"), outp);
            var edited = await svc.ProbeAsync(outp, default);
            Assert.Equal(2.0, edited.Duration.TotalSeconds, 0.2);
            Assert.True(edited.HasAudio);
            Assert.Equal(size, new FileInfo(inp).Length);
            Assert.Empty(Directory.GetFiles(dir, "*.part.mp4"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
