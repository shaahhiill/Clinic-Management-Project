import { Icon } from '@astryxdesign/core/Icon';
import { IconButton } from '@astryxdesign/core/IconButton';
import { TextInput, type TextInputProps } from '@astryxdesign/core/TextInput';
import { EyeIcon, EyeSlashIcon } from '@heroicons/react/24/outline';
import { useCallback, useState } from 'react';
import { createPortal } from 'react-dom';

type Props = Pick<TextInputProps, 'label' | 'description' | 'htmlName' | 'autoComplete' | 'value' | 'onChange' | 'status'>;

/** A password with a button inside the box that shows what was typed. It starts hidden every time. */
export function PasswordInput(props: Props) {
  const [isShown, setIsShown] = useState(false);
  // TextInput has no place for a button at its end, so this puts one into its box.
  const [box, setBox] = useState<Element | null>(null);
  const findBox = useCallback((input: HTMLInputElement | null) => setBox(input?.closest('.astryx-text-input') ?? null), []);
  const label = isShown ? 'Hide password' : 'Show password';
  return (
    <>
      <TextInput
        {...props}
        ref={findBox}
        placeholder=" "
        type={isShown ? 'text' : 'password'}
        autoCapitalize="off"
        hasAutoCorrect={false}
        hasSpellCheck={false}
      />
      {box &&
        createPortal(
          <IconButton
            label={label}
            tooltip={label}
            variant="ghost"
            size="sm"
            icon={<Icon icon={isShown ? EyeSlashIcon : EyeIcon} />}
            onClick={() => setIsShown(!isShown)}
          />,
          box,
        )}
    </>
  );
}
