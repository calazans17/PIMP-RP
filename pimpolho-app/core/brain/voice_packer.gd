class_name PimpolhoVoicePacker
## Prepara uma gravação do microfone pra mandar pro Core: mono, 16 kHz,
## PCM 16 bits — o formato que o Whisper usa. Diminui o tamanho em ~5x em
## relação ao áudio cru (44,1 kHz estéreo), o que importa no Wi-Fi do celular.

const TARGET_RATE := 16000

## Devolve os bytes PCM 16 bits mono 16 kHz, ou vazio se o formato não for suportado.
static func to_pcm16_mono_16k(stream: AudioStreamWAV) -> PackedByteArray:
	var out := PackedByteArray()
	if stream == null or stream.format != AudioStreamWAV.FORMAT_16_BITS or stream.mix_rate <= 0:
		return out
	var data := stream.data
	var channels := 2 if stream.stereo else 1
	var frames := data.size() / (2 * channels)
	var out_frames := int(float(frames) * TARGET_RATE / stream.mix_rate)
	out.resize(out_frames * 2)
	var step := float(stream.mix_rate) / TARGET_RATE
	for i in out_frames:
		var offset := int(i * step) * channels * 2
		var sample := data.decode_s16(offset)
		if channels == 2:
			sample = (sample + data.decode_s16(offset + 2)) / 2
		out.encode_s16(i * 2, sample)
	return out

static func duration_seconds(stream: AudioStreamWAV) -> float:
	if stream == null or stream.mix_rate <= 0:
		return 0.0
	var bytes_per_frame := (2 if stream.stereo else 1) * (2 if stream.format == AudioStreamWAV.FORMAT_16_BITS else 1)
	return float(stream.data.size()) / bytes_per_frame / stream.mix_rate
