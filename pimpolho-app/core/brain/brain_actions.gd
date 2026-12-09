extends Node
class_name PimpolhoBrainActions
## Traduz as "ações" que chegam do Core em coisas que o Pimpolho faz na tela.
## É o par do catálogo de ferramentas do Core (pimpolho-core/.../ToolCatalog.cs):
## ferramenta nova lá = um `match` novo aqui.
##
## Também cuida do ciclo de estado de uma conversa:
##   usuário manda -> THINKING -> (falar -> SPEAKING por um tempo) -> IDLE.
## Se ele estiver dormindo, não acorda sozinho: quem decide é o cérebro
## (ação fazer_acao "acordar").

signal speech(text: String, seconds: float)
## A voz desta fala vem do Core (Piper): a Voice não usa a voz do celular.
## Sai ANTES do speech.
signal voice_expected(parts: int)
## A fala tem risada ("haha"): o Core tirou ela da voz e o app toca a risadinha de robô.
## Sai antes do voice_expected (a risada toca primeiro, no lugar do bipe).
signal laughed
## Áudio da fala gerado no Core (WAV).
signal voice_audio(wav: PackedByteArray)
signal panel(title: String, text: String)
## Aviso que o Core mandou por conta própria (vira item do painel de alertas).
signal alert(item: Dictionary)
## Pedidos pendentes (em andamento, com pull request aberto ou que falharam): a lista inteira.
signal projects(items: Array)
## Comando pro app: ouvir_ligar, ouvir_desligar, atualizar.
signal app_command(command: String)
## Timer/alarme/lembrete (ou cancelar) pedido ao cérebro: quem guarda e toca é o PimpolhoAlarmClock.
signal alarm_requested(args: Dictionary)

const EMOTIONS := {
	"normal": PimpolhoEmotion.Emotion.NORMAL,
	"feliz": PimpolhoEmotion.Emotion.HAPPY,
	"confuso": PimpolhoEmotion.Emotion.CONFUSED,
	"orgulhoso": PimpolhoEmotion.Emotion.PROUD,
	"irritado": PimpolhoEmotion.Emotion.ANNOYED,
	"triste": PimpolhoEmotion.Emotion.SAD,
	"assustado": PimpolhoEmotion.Emotion.SCARED,
	"sonolento": PimpolhoEmotion.Emotion.SLEEPY,
	"focado": PimpolhoEmotion.Emotion.FOCUSED,
	"erro": PimpolhoEmotion.Emotion.ERROR,
}

var pimpolho: Node
var state_machine: PimpolhoStateMachine
var life_controller: PimpolhoLifeController
## Pra boca não parar no meio: ele segue SPEAKING enquanto a voz ainda está falando.
var voice: PimpolhoVoice

var _speech_id := 0
var _waiting_turn := ""
## Sem "done" nesse tempo, ele desiste de esperar (o Core desiste com 120 s).
const TURN_TIMEOUT := 150.0

## Chamado quando o usuário manda uma mensagem (antes da resposta chegar).
func begin_turn(message_id: String) -> void:
	_waiting_turn = message_id
	# Digitando, ele já estava em LISTENING (que conta como interação no
	# LifeController). Sem passar por lá (ex: dormindo), conta aqui.
	if state_machine.current_state != PimpolhoState.State.LISTENING:
		life_controller.notify_user_interaction()
	if state_machine.current_state != PimpolhoState.State.SLEEPING:
		state_machine.change_state(PimpolhoState.State.THINKING)
	if is_inside_tree():
		get_tree().create_timer(TURN_TIMEOUT).timeout.connect(func():
			if _waiting_turn == message_id:
				end_turn(message_id)
				_say("Me perdi pensando nisso. Tenta de novo?")
		)

func is_waiting() -> bool:
	return _waiting_turn != ""

## A conexão caiu no meio da resposta: para de "pensar". Devolve true se estava esperando.
func abandon_turn() -> bool:
	if _waiting_turn == "":
		return false
	end_turn(_waiting_turn)
	return true

## "done" do Core: se ele ainda está "pensando" (não falou nada), volta ao normal.
func end_turn(message_id: String) -> void:
	if message_id != _waiting_turn:
		return
	_waiting_turn = ""
	if state_machine.current_state == PimpolhoState.State.THINKING:
		state_machine.change_state(PimpolhoState.State.IDLE)

## Aplica uma ação. Devolve false se não reconheceu ou não deu pra fazer.
func apply(name: String, args: Dictionary) -> bool:
	match name:
		"falar":
			var audio := str(args.get("audio", ""))
			if bool(args.get("risada", false)):
				laughed.emit()
			if audio != "" or str(args.get("voz", "")) == "servidor":
				voice_expected.emit(int(args.get("partes", 1)))
			if audio != "":
				voice_audio.emit(Marshalls.base64_to_raw(audio))
			_say(str(args.get("texto", "")))
			return true
		"voz_audio":
			# O texto já apareceu no balão; agora chega o áudio dele.
			# Sem áudio (o Core não conseguiu gerar a tempo): fica só no balão. Não troca
			# pra voz do celular, que é outra voz: o Pimpolho tem uma voz só.
			# Sempre avisa (mesmo vazio): a voz conta quantos pedaços ainda faltam.
			var wav := str(args.get("audio", ""))
			voice_audio.emit(Marshalls.base64_to_raw(wav) if wav != "" else PackedByteArray())
			return true
		"mostrar_emocao":
			var key := str(args.get("emocao", "")).to_lower()
			if not EMOTIONS.has(key):
				return false
			var seconds := float(args.get("segundos", 4.0))
			pimpolho.suggest_emotion_temporarily(EMOTIONS[key], clampf(seconds, 1.0, 30.0))
			return true
		"ir_ate":
			return life_controller.command_go_to(str(args.get("lugar", "")))
		"fazer_acao":
			return life_controller.command_action(str(args.get("acao", "")))
		"comando_app":
			var command := str(args.get("comando", ""))
			if command not in ["ouvir_ligar", "ouvir_desligar", "atualizar", "servidor_principal",
					"servidor_reserva", "servidor_auto"]:
				return false
			app_command.emit(command)
			return true
		"alarme":
			if str(args.get("tipo", "")) not in ["timer", "alarme", "lembrete", "cancelar"]:
				return false
			alarm_requested.emit(args)
			return true
		"mostrar_painel":
			panel.emit(str(args.get("titulo", "")), str(args.get("texto", "")))
			return true
		"alerta":
			alert.emit(args)
			return true
		"projetos":
			projects.emit(args.get("itens", []))
			return true
	push_warning("Ação desconhecida do Core: %s" % name)
	return false

## Fala: balão (+ voz, via sinal `speech` -> PimpolhoVoice) + estado SPEAKING por um tempo proporcional ao texto, depois
## IDLE — a não ser que outra fala (ou outra troca de estado) aconteça antes.
func _say(text: String) -> void:
	if text.strip_edges() == "":
		return
	var seconds := clampf(text.length() * 0.065, 2.0, 15.0)
	speech.emit(text, seconds)
	if state_machine.current_state == PimpolhoState.State.SLEEPING:
		return  # fala dormindo (sonhando) sem mudar de estado
	state_machine.change_state(PimpolhoState.State.SPEAKING)
	_speech_id += 1
	var my_id := _speech_id
	_end_speaking_after(my_id, seconds)

## Volta ao normal depois do tempo do texto, mas só quando a voz terminar de verdade.
func _end_speaking_after(my_id: int, seconds: float) -> void:
	get_tree().create_timer(seconds).timeout.connect(func():
		if my_id != _speech_id or state_machine.current_state != PimpolhoState.State.SPEAKING:
			return
		if voice != null and voice.is_busy():
			_end_speaking_after(my_id, 0.3)
			return
		state_machine.change_state(PimpolhoState.State.IDLE)
	)
