// What guests say, for each kind of traveller that people can choose in the form. One of each list is picked at random.
// Nothing here says why they come or for how long, because the game asks that itself. At most 70 letters, and only normal ones.
module.exports = {
    polite: {
        label: 'Polite', about: 'Good morning, inspector!',
        hello: ['Good morning, inspector!', 'Hello! What a nice booth you have.', 'Hello, inspector. Thank you for your hard work.', 'Good day! I have all my papers, I think.'],
        approved: ['Thank you so much! Have a nice day.', 'How kind of you. Goodbye!', 'Thank you, inspector. You are the best one.'],
        denied: ['Oh. Well, thank you for your time.', 'I understand. I am a little sad now.', 'No problem. I will try again tomorrow.'],
    },
    grumpy: {
        label: 'Grumpy', about: 'I waited in that line for six hours.',
        hello: ['I waited in that line for six hours.', 'Finally. Are you always this slow?', 'Here, take it. Can we be quick?', 'It is cold, and your line is too long.'],
        approved: ['About time.', 'Was that so hard?', 'Good. Now I need a chair.'],
        denied: ['Six hours! For this!', 'I want to speak to your boss.', 'This is the worst border I have ever seen.'],
    },
    nervous: {
        label: 'Nervous', about: 'Is it hot in here? I am fine.',
        hello: ['Is it hot in here? I am fine.', 'Hello. I am not nervous. Why do you ask?', 'Please don\'t look at me like that.', 'My hands always shake. It is normal.'],
        approved: ['Really? I mean, of course. Thank you!', 'Oh! I can breathe again.', 'It worked? It worked!'],
        denied: ['I knew it. I knew it!', 'Please don\'t call the guards. I am going.', 'Oh no. What do I tell my mother?'],
    },
    dramatic: {
        label: 'Dramatic', about: 'My whole life has led to this booth.',
        hello: ['My whole life has led to this booth.', 'Inspector! My fate is in your hands.', 'I crossed mountains to stand here.', 'Remember this face. It will be famous.'],
        approved: ['I will write a song about you!', 'Freedom! I may cry now.', 'They will tell stories about this day!'],
        denied: ['You have broken my heart, inspector.', 'So this is how my story ends.', 'History will remember what you did!'],
    },
    suspicious: {
        label: 'Suspicious', about: 'You did not see me here.',
        hello: ['You did not see me here.', 'Everything is in order. Don\'t check it.', 'That is my real name. Probably.', 'If anybody asks, I was at home today.'],
        approved: ['Hehe. I mean, thank you.', 'You never saw me.', 'Too easy.'],
        denied: ['Then I know another way in.', 'Fine. I was never here.', 'Somebody talked. Who was it?'],
    },
};
