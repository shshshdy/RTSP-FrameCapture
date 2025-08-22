using FFmpeg.AutoGen;
using SkiaSharp;
using System;
/// <summary>
/// ffmpeg7.1.1 RTSP 拉流<br/>
/// navtive package win/linux <see href="https://github.com/BtbN/FFmpeg-Builds/releases/tag/latest"/> mac <see href="https://evermeet.cx/ffmpeg/"/>
/// </summary>
public unsafe class RTSPFrameCapture
{

    public static Action<byte[]>? ShowImage { get; set; }

    const int RECONNECT_DELAY = 3000;
    const int SAVE_INTERVAL = 5; // 每5帧保存一次

    public static void Pull(string url)
    {
        ffmpeg.RootPath = System.IO.Path.Combine(AppContext.BaseDirectory, "ffmpeg");

        ffmpeg.av_log_set_level(ffmpeg.AV_LOG_VERBOSE);
        ffmpeg.avdevice_register_all();
        ffmpeg.avformat_network_init();

        AVFormatContext* fmt_ctx = null;
        AVCodecContext* codec_ctx = null;
        AVFrame* frame = ffmpeg.av_frame_alloc();
        AVFrame* rgb_frame = ffmpeg.av_frame_alloc();
        AVPacket* pkt = ffmpeg.av_packet_alloc();
        SwsContext* sws_ctx = null;
        int frame_count = 0;

        try
        {
            while (true)
            {
                if (!InitializeRTSP(ref fmt_ctx, ref codec_ctx, ref sws_ctx, rgb_frame,url))
                {
                    System.Threading.Thread.Sleep(RECONNECT_DELAY);
                    continue;
                }

                while (ffmpeg.av_read_frame(fmt_ctx, pkt) >= 0)
                {
                    if (pkt->stream_index == GetVideoStreamIndex(fmt_ctx))
                    {
                        ProcessFrame(codec_ctx, frame, rgb_frame, sws_ctx, pkt, ref frame_count);
                    }
                    ffmpeg.av_packet_unref(pkt);
                }
                Cleanup(ref fmt_ctx, ref codec_ctx, ref sws_ctx);
            }
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_frame_free(&rgb_frame);
            ffmpeg.av_packet_free(&pkt);
            ffmpeg.avformat_network_deinit();
        }
    }

    private static bool InitializeRTSP(ref AVFormatContext* fmt_ctx, ref FFmpeg.AutoGen.AVCodecContext* codec_ctx,
                              ref SwsContext* sws_ctx, AVFrame* rgb_frame,string url)
    {
        fmt_ctx = ffmpeg.avformat_alloc_context();
        AVDictionary* opts = null;
        ffmpeg.av_dict_set(&opts, "rtsp_transport", "tcp", 0);
        ffmpeg.av_dict_set(&opts, "stimeout", "5000000", 0);

        fixed (AVFormatContext** to_fmt_ctx = &fmt_ctx)
        {
            if (ffmpeg.avformat_open_input(to_fmt_ctx, url, null, &opts) != 0)
            {
                Console.WriteLine("RTSP连接失败");
                return false;
            }
        }



        if (ffmpeg.avformat_find_stream_info(fmt_ctx, null) < 0)
        {
            Console.WriteLine("获取流信息失败");
            return false;
        }

        int stream_idx = ffmpeg.av_find_best_stream(fmt_ctx, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
        if (stream_idx < 0)
        {
            Console.WriteLine("未找到视频流");
            return false;
        }

        AVStream* stream = fmt_ctx->streams[stream_idx];
        AVCodec* codec = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);
        if (codec == null)
        {
            Console.WriteLine("不支持的编解码器");
            return false;
        }

        codec_ctx = ffmpeg.avcodec_alloc_context3(codec);
        ffmpeg.avcodec_parameters_to_context(codec_ctx, stream->codecpar);
        codec_ctx->thread_count = Environment.ProcessorCount;

        // 尝试启用硬件加速
        if (TryEnableHardwareAccel(ref codec_ctx) < 0)
        {
            Console.WriteLine("硬件加速不可用，使用软件解码");
        }

        if (ffmpeg.avcodec_open2(codec_ctx, codec, null) < 0)
        {
            Console.WriteLine("解码器打开失败");
            return false;
        }

        // 初始化图像转换器(YUV→RGB)
        sws_ctx = ffmpeg.sws_getContext(
            codec_ctx->width, codec_ctx->height, codec_ctx->pix_fmt,
            codec_ctx->width, codec_ctx->height, AVPixelFormat.AV_PIX_FMT_RGBA,
            ffmpeg.SWS_BILINEAR, null, null, null);

        // 分配RGB帧缓冲区
        rgb_frame->format = (int)AVPixelFormat.AV_PIX_FMT_RGBA;
        rgb_frame->width = codec_ctx->width;
        rgb_frame->height = codec_ctx->height;
        ffmpeg.av_frame_get_buffer(rgb_frame, 32);

        return true;
    }

    private static int TryEnableHardwareAccel(ref AVCodecContext* codec_ctx)
    {
        AVBufferRef* hw_device_ctx = null;
        if (ffmpeg.av_hwdevice_ctx_create(&hw_device_ctx, AVHWDeviceType.AV_HWDEVICE_TYPE_CUDA, null, null, 0) == 0)
        {
            codec_ctx->hw_device_ctx = ffmpeg.av_buffer_ref(hw_device_ctx);

            var getFormatDelegate = new AVCodecContext_get_format(GetHwFormat);
            codec_ctx->get_format = getFormatDelegate;

            return 0;
        }
        return -1;
    }

    private static AVPixelFormat GetHwFormat(AVCodecContext* ctx, AVPixelFormat* pix_fmts)
    {
        while (*pix_fmts != AVPixelFormat.AV_PIX_FMT_NONE)
        {
            if (*pix_fmts == AVPixelFormat.AV_PIX_FMT_CUDA)
                return *pix_fmts;
            pix_fmts++;
        }
        return AVPixelFormat.AV_PIX_FMT_NONE;
    }

    private static int GetVideoStreamIndex(AVFormatContext* fmt_ctx)
    {
        for (uint i = 0; i < fmt_ctx->nb_streams; i++)
        {
            if (fmt_ctx->streams[i]->codecpar->codec_type == AVMediaType.AVMEDIA_TYPE_VIDEO)
                return (int)i;
        }
        return -1;
    }

    private static void ProcessFrame(AVCodecContext* codec_ctx, AVFrame* frame, AVFrame* rgb_frame,
                           SwsContext* sws_ctx, AVPacket* pkt, ref int frame_count)
    {
        int ret = ffmpeg.avcodec_send_packet(codec_ctx, pkt);
        while (ret >= 0)
        {
            ret = ffmpeg.avcodec_receive_frame(codec_ctx, frame);
            if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF)
                break;

            // 转换色彩空间
            ffmpeg.sws_scale(sws_ctx, frame->data, frame->linesize, 0,
                            codec_ctx->height, rgb_frame->data, rgb_frame->linesize);

            // 每5帧保存一次
            if (++frame_count % SAVE_INTERVAL == 0)
            {
                Convert2Img(rgb_frame);
            }
        }
    }

    private static void Convert2Img(AVFrame* frame)
    {

        // 创建SKImageInfo
        var info = new SKImageInfo(
            frame->width,
            frame->height,
            SKColorType.Rgba8888,
            SKAlphaType.Premul);

        // 创建SKImage
        var image = SKImage.FromPixelCopy(info, (IntPtr)frame->data[0], frame->linesize[0]);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);

        ShowImage?.Invoke(data.ToArray());

    }

    private static void Cleanup(ref AVFormatContext* fmt_ctx, ref AVCodecContext* codec_ctx, ref SwsContext* sws_ctx)
    {
        if (sws_ctx != null)
        {
            ffmpeg.sws_freeContext(sws_ctx);
            sws_ctx = null;
        }
        if (codec_ctx != null)
        {
            fixed (AVCodecContext** to_codec_ctx = &codec_ctx)
                ffmpeg.avcodec_free_context(to_codec_ctx);
            codec_ctx = null;
        }
        if (fmt_ctx != null)
        {
            fixed (AVFormatContext** to_fmt_ctx = &fmt_ctx)
                ffmpeg.avformat_close_input(to_fmt_ctx);
            fmt_ctx = null;
        }
    }
}
