export default ({check}) => {
  check.by(0.5, () => document.body.textContent.includes('Lives 3'), 'it shows the lives');
  check.by(1.5, () => document.body.textContent.includes('1 s'), 'it shows the time');
};
