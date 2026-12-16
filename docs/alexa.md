# Pimpolho na Alexa (Echo Dot)

"Alexa, abre o Pimpolho" e a conversa vai direto pro cérebro do Pimpolho (o mesmo do
app: assinatura, memória, rotinas). Na Echo é só voz: animação, chapéu e painel ficam
pro app. Coisas que pedem confirmação na tela (mandar e-mail, mexer em projeto) ele
recusa pela Alexa e manda fazer pelo app.

É uma skill **privada, em modo de desenvolvimento**: só funciona nas Echos da sua conta
Amazon, não vai pra loja e não precisa de certificação.

## Como funciona

- A Amazon manda um POST pro `/alexa` do servidor (`https://SEU-DOMINIO/alexa`).
- O Core confere que o pedido é mesmo da Amazon (certificado de `echo-api.amazon.com`,
  assinatura do corpo, horário de até 150 s) e que é da **sua** skill (`ALEXA_SKILL_ID`).
  Sem `ALEXA_SKILL_ID`, o endereço nem existe (404).
- O cérebro sabe que a conversa é pela Echo (sem tela) e responde tudo na fala; no
  registro da conversa a frase fica marcada "(pela Alexa)", pra ele não confundir de onde veio.
- Cada conversa aparece no log: `Alexa ouviu "..." e respondeu em N ms: "..."`.
- Rapidez: "abre o Pimpolho" já acorda o cérebro enquanto a Echo diz oi, e a resposta sai
  assim que ele fala (não espera ele terminar de anotar memória e afins).
- A Alexa só espera 8 s. Se o Pimpolho demorar mais de ~5 s, ele diz "me pergunta
  'e aí?'" e a resposta fica guardada: na próxima fala ela sai.
- A voz é a do Pimpolho (Thalita da Azure, com a risadinha): o Core gera a fala em MP3 e
  a Echo busca em `/alexa/audio/<nome-aleatório>.mp3` (some em 10 min). Se a Azure falhar
  ou demorar mais de 2,5 s, aquela resposta sai com a voz da própria Alexa.
- Pra sair: "tchau", "sair", "chega", "pode sair", "fecha o pimpolho" (ou o "Alexa, para"
  de sempre). Ficar quieto também fecha: ele pergunta "mais alguma coisa?" e, sem resposta,
  encerra.

## Passo a passo (uma vez só)

1. Entra em https://developer.amazon.com/alexa/console/ask com **a mesma conta Amazon da
   Echo Dot** e clica em **Create Skill**.
2. Nome: `Pimpolho`. Idioma: **Portuguese (BR)**. Tipo: **Other** → **Custom** →
   hospedagem **Provision your own**. Template: **Start from Scratch**.
3. No menu da esquerda, **Interaction Model → JSON Editor**: apaga tudo, cola o JSON
   abaixo e clica **Save** e depois **Build skill**.
4. **Endpoint** → **HTTPS** → Default Region: `https://68-211-179-76.sslip.io/alexa`
   e no tipo de certificado escolhe **"My development endpoint has a certificate from a
   trusted certificate authority"**. **Save**.
5. Copia o **Skill ID** (começa com `amzn1.ask.skill.`, aparece no topo do Endpoint ou
   na lista de skills).
6. Na VM:
   ```bash
   cd ~/PIMP-RP/deploy/oracle
   echo 'ALEXA_SKILL_ID=amzn1.ask.skill.COLE-AQUI' >> .env
   sudo docker compose up -d core
   ```
7. No console, aba **Test** → muda "Off" pra **Development**. Pode testar digitando
   "abre o pimpolho" ali mesmo, e depois falando com a Echo.

Pra usar a voz da Alexa em vez da do Pimpolho: `Alexa__VozDoPimpolho=false` no `.env`
(e, se quiser outra voz da Amazon, `Alexa__Voz=Vitoria`, `Camila` ou `Ricardo`).

## Modelo de interação (cola no JSON Editor)

O `texto` pega qualquer frase: os exemplos variados só ensinam a Alexa que ali cabe
frase livre. De propósito **não tem** `AMAZON.FallbackIntent`: com ele, a Alexa joga fora
(sem o texto) toda frase que acha "fora do assunto", e o Pimpolho só ouviria "não entendi".

Dá pra falar direto, sem abrir antes: "Alexa, pede pro Pimpolho trocar o chapéu" ou
"Alexa, pergunta pro Pimpolho como tá o tempo".

```json
{
  "interactionModel": {
    "languageModel": {
      "invocationName": "pimpolho",
      "intents": [
        {
          "name": "ConversaIntent",
          "slots": [{ "name": "texto", "type": "FRASE_LIVRE" }],
          "samples": ["{texto}"]
        },
        { "name": "AMAZON.CancelIntent", "samples": [] },
        { "name": "AMAZON.HelpIntent", "samples": [] },
        { "name": "AMAZON.StopIntent", "samples": ["tchau", "tchau pimpolho", "pode ir", "valeu", "sair", "pode sair", "chega", "fecha o pimpolho"] },
        { "name": "AMAZON.NavigateHomeIntent", "samples": [] },
        { "name": "AMAZON.YesIntent", "samples": [] },
        { "name": "AMAZON.NoIntent", "samples": [] }
      ],
      "types": [
        {
          "name": "FRASE_LIVRE",
          "values": [
            { "name": { "value": "e aí" } },
            { "name": { "value": "como tá o tempo hoje" } },
            { "name": { "value": "me conta uma piada" } },
            { "name": { "value": "o que eu tenho pra fazer amanhã" } },
            { "name": { "value": "lembra que eu gosto de café sem açúcar" } },
            { "name": { "value": "troca o seu chapéu" } },
            { "name": { "value": "você tá bem" } },
            { "name": { "value": "quanto é sete vezes oito" } },
            { "name": { "value": "me ajuda a escolher um filme pra hoje à noite" } },
            { "name": { "value": "qual a capital da austrália" } },
            { "name": { "value": "tenho algum e-mail novo" } },
            { "name": { "value": "me explica como funciona um buraco negro" } },
            { "name": { "value": "boa noite" } },
            { "name": { "value": "oi" } },
            { "name": { "value": "o que você acha de pizza de abacaxi" } },
            { "name": { "value": "me lembra de tirar o lixo às oito" } },
            { "name": { "value": "fala alguma coisa engraçada" } },
            { "name": { "value": "qual foi a última coisa que eu te pedi" } },
            { "name": { "value": "como ficou o projeto" } },
            { "name": { "value": "eu tô cansado hoje" } }
          ]
        }
      ]
    }
  }
}
```

## Se não funcionar

- `sudo docker compose logs core --tail 100 | grep -i alexa` mostra por que um pedido
  foi recusado ("assinatura não confere", "skill de outra pessoa", etc.).
- Testar no console falha com "There was a problem with the requested skill's response":
  confere o endpoint (com `/alexa` no fim) e se o `ALEXA_SKILL_ID` é o mesmo da skill.
