## Mapeamento PADRÃO (fallback) de estado operacional -> emoção sugerida.
##
## Isso NÃO é uma regra rígida tipo "Speaking = Feliz pra sempre" — é só o
## melhor chute de hoje pra quando ninguém mais está decidindo a emoção
## (ainda não existe Core/IA lendo contexto real e escolhendo como o
## Pimpolho deveria estar se sentindo). Por isso mora isolado aqui, num
## arquivo próprio dentro de core/state/ — junto dos outros dois conceitos
## que ele relaciona (PimpolhoState e PimpolhoEmotion), mas sem entrar nem
## em pimpolho.gd (visual) nem em state_machine.gd (estado em si). Trocar
## esse mapeamento no futuro (ou fazer ele depender de mais coisa que só o
## estado) não deveria exigir mexer em nenhum dos dois.
class_name PimpolhoStateEmotionDefaults

## Thinking podia ser "Confuso" ou "Focado" — os dois fazem sentido. Ficou
## Confuso aqui só pra cada um dos 5 estados ter uma expressão visualmente
## diferente das outras (Listening já usa Focado); é uma linha pra trocar
## se preferir do outro jeito.
const DEFAULTS := {
	PimpolhoState.State.IDLE: PimpolhoEmotion.Emotion.NORMAL,
	PimpolhoState.State.LISTENING: PimpolhoEmotion.Emotion.FOCUSED,
	PimpolhoState.State.THINKING: PimpolhoEmotion.Emotion.CONFUSED,
	PimpolhoState.State.SPEAKING: PimpolhoEmotion.Emotion.HAPPY,
	PimpolhoState.State.SLEEPING: PimpolhoEmotion.Emotion.SLEEPY,
}

static func for_state(state: PimpolhoState.State) -> PimpolhoEmotion.Emotion:
	return DEFAULTS.get(state, PimpolhoEmotion.Emotion.NORMAL)
