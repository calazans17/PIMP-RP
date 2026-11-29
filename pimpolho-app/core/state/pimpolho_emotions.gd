## Emoções visuais do Pimpolho (dossiê, seção 5 "Arte" + seção 6 "Perfis de voz").
##
## É um conceito separado da PimpolhoState: aquela é sobre o que o Pimpolho
## está FAZENDO (ocioso, ouvindo, pensando, falando, dormindo); isso aqui é
## sobre a "expressão do rosto" dele, que pode mudar independente do que
## estiver fazendo. Cada emoção tem um PNG próprio em
## pimpolho/sprites/expressions/, todos com o mesmo corpo e a mesma área de
## rosto — só olhos/boca mudam.
class_name PimpolhoEmotion

enum Emotion {
	NORMAL,
	HAPPY,
	CONFUSED,
	PROUD,
	ANNOYED,
	SAD,
	SCARED,
	SLEEPY,
	FOCUSED,
	ERROR,
}

const FILE_NAMES := {
	Emotion.NORMAL: "pimpolho_normal.png",
	Emotion.HAPPY: "pimpolho_happy.png",
	Emotion.CONFUSED: "pimpolho_confused.png",
	Emotion.PROUD: "pimpolho_proud.png",
	Emotion.ANNOYED: "pimpolho_annoyed.png",
	Emotion.SAD: "pimpolho_sad.png",
	Emotion.SCARED: "pimpolho_scared.png",
	Emotion.SLEEPY: "pimpolho_sleepy.png",
	Emotion.FOCUSED: "pimpolho_focused.png",
	Emotion.ERROR: "pimpolho_error.png",
}

const DISPLAY_NAMES := {
	Emotion.NORMAL: "Normal",
	Emotion.HAPPY: "Feliz",
	Emotion.CONFUSED: "Confuso",
	Emotion.PROUD: "Orgulhoso",
	Emotion.ANNOYED: "Irritado",
	Emotion.SAD: "Triste",
	Emotion.SCARED: "Assustado",
	Emotion.SLEEPY: "Sonolento",
	Emotion.FOCUSED: "Focado",
	Emotion.ERROR: "Erro",
}

## Ordem fixa usada pra popular o dropdown de debug do HUD.
const ORDER := [
	Emotion.NORMAL, Emotion.HAPPY, Emotion.CONFUSED, Emotion.PROUD, Emotion.ANNOYED,
	Emotion.SAD, Emotion.SCARED, Emotion.SLEEPY, Emotion.FOCUSED, Emotion.ERROR,
]
